using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TechInventory.Api.Authentication;
using TechInventory.Domain.Entities;
using TechInventory.Domain.Enums;
using TechInventory.Infrastructure.Persistence;
using TechInventory.IntegrationTests.ApiKeys;
using static TechInventory.IntegrationTests.ApiKeys.ApiKeyTestSupport;

namespace TechInventory.IntegrationTests.Notifications;

/// <summary>
/// Spec 008 — channel capture and the notification feed over real HTTP, with real
/// locally-issued bearer tokens and real API keys (no TestAuth bypass).
/// </summary>
[Collection("ApiKeyUnthrottled")]
public sealed class NotificationFeedTests(ApiKeyUnthrottledTestHostFactory factory)
    : IClassFixture<ApiKeyUnthrottledTestHostFactory>
{
    private const string AdminUser = "bell-admin";
    private const string SecondAdminUser = "bell-admin-2";
    private const string MemberUser = "bell-member";
    private const string Password = "Str0ng!TestPassword";

    private sealed record References(Guid CategoryId, Guid OwnerId, Guid LocationId);

    private sealed record Setup(HttpClient Admin, HttpClient Key, CreatedKeyDto KeyInfo, References Refs);

    private sealed record FeedDto(
        IReadOnlyList<ItemDto> Items,
        int UnreadCount,
        DateTimeOffset? LastSeenAt,
        int TotalCount,
        int Page,
        int PageSize);

    private sealed record ItemDto(
        Guid Id,
        DateTimeOffset OccurredAt,
        string Action,
        string Channel,
        Guid? DeviceId,
        string DeviceName,
        string? ApiKeyName,
        bool Unread);

    private async Task<Setup> ArrangeAsync()
    {
        await ResetDatabaseAsync(factory);
        await EnsureHouseholdAsync(factory);
        await ResetAndSeedLocalUserAsync(factory, OwnerRole.Admin, AdminUser, Password);

        References refs;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category(Guid.NewGuid(), "Health");
            var owner = new Owner(Guid.NewGuid(), "Brian");
            var location = new Location(Guid.NewGuid(), "Master Bedroom", LocationType.Home);
            db.AddRange(category, owner, location);
            await db.SaveChangesAsync();
            refs = new References(category.Id, owner.Id, location.Id);
        }

        var admin = await BearerClientAsync(AdminUser);
        var created = await admin.PostAsJsonAsync("/api/v1/api-keys", new { name = "home-assistant", scope = "inventory.write" }, JsonOptions);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var keyInfo = (await created.Content.ReadFromJsonAsync<CreatedKeyDto>(JsonOptions))!;

        var key = factory.CreateClient();
        UseApiKey(key, keyInfo.Key);
        return new Setup(admin, key, keyInfo, refs);
    }

    private async Task<HttpClient> BearerClientAsync(string username)
    {
        var client = factory.CreateClient();
        UseBearer(client, await LoginAsync(client, username, Password));
        return client;
    }

    private static async Task<Guid> CreateDeviceAsync(HttpClient client, References refs, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/v1/devices",
            new { name, categoryId = refs.CategoryId, ownerId = refs.OwnerId, locationId = refs.LocationId },
            JsonOptions);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<FeedDto> GetFeedAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync("/api/v1/notifications" + query);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<FeedDto>(JsonOptions))!;
    }

    private static Task<HttpResponseMessage> MarkSeenAsync(HttpClient client, DateTimeOffset seenThrough)
        => client.PostAsJsonAsync("/api/v1/notifications/seen", new { seenThrough }, JsonOptions);

    private async Task<IReadOnlyList<AuditEvent>> DeviceEventsAsync(Guid deviceId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AuditEvents.AsNoTracking()
            .Where(entity => entity.EntityType == nameof(Device) && entity.EntityId == deviceId.ToString())
            .ToListAsync();
    }

    private async Task SeedAuditEventAsync(AuditEvent auditEvent)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AuditEvents.Add(auditEvent);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ApiKeyCreate_IsRecordedAsApiAndAppearsUnreadInTheFeed()
    {
        // AC-1, AC-4.
        var setup = await ArrangeAsync();

        var deviceId = await CreateDeviceAsync(setup.Key, setup.Refs, "Braun Series 9 Pro Electric Shaver");

        var created = (await DeviceEventsAsync(deviceId)).Single(entity => entity.Action == AuditAction.Created);
        created.Channel.Should().Be(AuditChannel.Api);
        created.ApiKeySelector.Should().Be(setup.KeyInfo.Selector);

        var raw = await (await setup.Admin.GetAsync("/api/v1/notifications")).Content.ReadAsStringAsync();
        raw.Should().NotContain(setup.KeyInfo.Selector, "the selector is key material (spec 005 §4.5)");

        var feed = await GetFeedAsync(setup.Admin);
        feed.UnreadCount.Should().Be(1);
        feed.LastSeenAt.Should().BeNull();
        var item = feed.Items.Should().ContainSingle().Subject;
        item.Action.Should().Be("created");
        item.Channel.Should().Be("api");
        item.DeviceId.Should().Be(deviceId);
        item.DeviceName.Should().Be("Braun Series 9 Pro Electric Shaver");
        item.ApiKeyName.Should().Be("home-assistant");
        item.Unread.Should().BeTrue();
    }

    [Fact]
    public async Task BearerCreate_IsRecordedAsUiAndNeverAppears()
    {
        // AC-2, AC-5.
        var setup = await ArrangeAsync();

        var deviceId = await CreateDeviceAsync(setup.Admin, setup.Refs, "Added in the UI");

        var created = (await DeviceEventsAsync(deviceId)).Single(entity => entity.Action == AuditAction.Created);
        created.Channel.Should().Be(AuditChannel.Ui);
        created.ApiKeySelector.Should().BeNull();

        var feed = await GetFeedAsync(setup.Admin);
        feed.Items.Should().BeEmpty();
        feed.UnreadCount.Should().Be(0);
    }

    [Fact]
    public async Task ApiKeyDelete_AppearsAsDeletedAndLinksToTheDisposedDevice()
    {
        // AC-3.
        var setup = await ArrangeAsync();
        var deviceId = await CreateDeviceAsync(setup.Admin, setup.Refs, "Old Router");

        var delete = await setup.Key.DeleteAsync($"/api/v1/devices/{deviceId}");
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent, await delete.Content.ReadAsStringAsync());

        var feed = await GetFeedAsync(setup.Admin);
        var item = feed.Items.Should().ContainSingle().Subject;
        item.Action.Should().Be("deleted");
        item.DeviceId.Should().Be(deviceId);
        item.DeviceName.Should().Be("Old Router");

        var device = await setup.Admin.GetAsync($"/api/v1/devices/{deviceId}");
        device.StatusCode.Should().Be(HttpStatusCode.OK, "deletes are soft, so the entry's link still resolves");
    }

    [Fact]
    public async Task UpdatesOtherEntitiesAndLegacyRows_NeverAppear()
    {
        // AC-5.
        var setup = await ArrangeAsync();
        var selector = setup.KeyInfo.Selector;

        await SeedAuditEventAsync(new AuditEvent(Guid.NewGuid(), "x", "Device", Guid.NewGuid().ToString(), AuditAction.Updated, "{}", "{}", AuditChannel.Api, selector));
        await SeedAuditEventAsync(new AuditEvent(Guid.NewGuid(), "x", "Brand", Guid.NewGuid().ToString(), AuditAction.Created, "null", "{}", AuditChannel.Api, selector));
        await SeedAuditEventAsync(new AuditEvent(Guid.NewGuid(), "x", "Device", Guid.NewGuid().ToString(), AuditAction.Created, "null", "{\"name\":\"Pre-migration\"}"));
        await SeedAuditEventAsync(new AuditEvent(Guid.NewGuid(), "x", "Device", Guid.NewGuid().ToString(), AuditAction.Created, "null", "{\"name\":\"Seeded\"}", AuditChannel.System));

        (await GetFeedAsync(setup.Admin)).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownDevice_FallsBackToThePayloadName()
    {
        var setup = await ArrangeAsync();
        await SeedAuditEventAsync(new AuditEvent(
            Guid.NewGuid(), "x", "Device", Guid.NewGuid().ToString(), AuditAction.Created, "null", "{\"name\":\"Ghost\"}", AuditChannel.Mcp, setup.KeyInfo.Selector));

        var item = (await GetFeedAsync(setup.Admin)).Items.Should().ContainSingle().Subject;

        item.DeviceName.Should().Be("Ghost");
        item.Channel.Should().Be("mcp");
    }

    [Fact]
    public async Task MarkSeen_ClearsOnlyTheCallersBadge()
    {
        // AC-6.
        var setup = await ArrangeAsync();
        await ResetAndSeedLocalUserAsync(factory, OwnerRole.Admin, SecondAdminUser, Password);
        var secondAdmin = await BearerClientAsync(SecondAdminUser);
        await CreateDeviceAsync(setup.Key, setup.Refs, "Thermostat");
        var newest = (await GetFeedAsync(setup.Admin)).Items[0].OccurredAt;

        (await MarkSeenAsync(setup.Admin, newest)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var mine = await GetFeedAsync(setup.Admin);
        mine.UnreadCount.Should().Be(0);
        mine.LastSeenAt.Should().Be(newest);
        mine.Items.Should().OnlyContain(item => !item.Unread);
        (await GetFeedAsync(secondAdmin)).UnreadCount.Should().Be(1);
    }

    [Fact]
    public async Task EventAfterSeenThrough_StaysUnread()
    {
        // AC-7.
        var setup = await ArrangeAsync();
        await CreateDeviceAsync(setup.Key, setup.Refs, "First");
        var shown = (await GetFeedAsync(setup.Admin)).Items[0].OccurredAt;
        await CreateDeviceAsync(setup.Key, setup.Refs, "Arrived while the dropdown was open");

        (await MarkSeenAsync(setup.Admin, shown)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var feed = await GetFeedAsync(setup.Admin);
        feed.UnreadCount.Should().Be(1);
        feed.Items[0].DeviceName.Should().Be("Arrived while the dropdown was open");
        feed.Items[0].Unread.Should().BeTrue();
    }

    [Fact]
    public async Task MarkSeen_NeverMovesBackwardsAndRejectsTheFuture()
    {
        // AC-8.
        var setup = await ArrangeAsync();
        var now = DateTimeOffset.UtcNow;

        (await MarkSeenAsync(setup.Admin, now)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await MarkSeenAsync(setup.Admin, now.AddHours(-1))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetFeedAsync(setup.Admin)).LastSeenAt.Should().Be(now);

        (await MarkSeenAsync(setup.Admin, now.AddHours(1))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await setup.Admin.PostAsJsonAsync("/api/v1/notifications/seen", new { }, JsonOptions)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Access_IsAdminBearerOnly()
    {
        // AC-9.
        var setup = await ArrangeAsync();
        await ResetAndSeedLocalUserAsync(factory, OwnerRole.Member, MemberUser, Password);
        var member = await BearerClientAsync(MemberUser);
        var anonymous = factory.CreateClient();

        foreach (var (client, expected) in new[]
        {
            (member, HttpStatusCode.Forbidden),
            (setup.Key, HttpStatusCode.Forbidden),
            (anonymous, HttpStatusCode.Unauthorized),
        })
        {
            (await client.GetAsync("/api/v1/notifications")).StatusCode.Should().Be(expected);
            (await MarkSeenAsync(client, DateTimeOffset.UtcNow)).StatusCode.Should().Be(expected);
        }
    }

    [Fact]
    public async Task Paging_DefaultsTo25AndRejectsOversizedPages()
    {
        // AC-10.
        var setup = await ArrangeAsync();
        await CreateDeviceAsync(setup.Key, setup.Refs, "Older");
        await CreateDeviceAsync(setup.Key, setup.Refs, "Newer");

        var feed = await GetFeedAsync(setup.Admin);
        feed.PageSize.Should().Be(25);
        feed.Items.Select(item => item.DeviceName).Should().Equal("Newer", "Older");

        (await setup.Admin.GetAsync("/api/v1/notifications?pageSize=201")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await setup.Admin.GetAsync("/api/v1/notifications?page=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(null, "/api/v1/devices", AuditChannel.Ui)]
    [InlineData("sel123", "/api/v1/devices", AuditChannel.Api)]
    [InlineData("sel123", "/api/mcp", AuditChannel.Mcp)]
    [InlineData("sel123", "/API/MCP/anything", AuditChannel.Mcp)]
    [InlineData("sel123", "/api/mcpish", AuditChannel.Api)]
    public void OriginAccessor_ResolvesTheChannel(string? selector, string path, AuditChannel expected)
    {
        // AC-11 (spec 008 §4.2).
        var claims = new List<Claim> { new("sub", "owner-1") };
        if (selector is not null)
        {
            claims.Add(new Claim(ApiKeyAuthenticationHandler.SelectorClaimType, selector));
        }

        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        context.Request.Path = path;

        var origin = new HttpContextRequestOriginAccessor(new HttpContextAccessor { HttpContext = context }).GetCurrentOrigin();

        origin.Channel.Should().Be(expected);
        origin.ApiKeySelector.Should().Be(selector);
    }

    [Fact]
    public void OriginAccessor_WithoutAnAuthenticatedRequest_IsSystem()
    {
        new HttpContextRequestOriginAccessor(new HttpContextAccessor()).GetCurrentOrigin().Channel.Should().Be(AuditChannel.System);

        var anonymous = new DefaultHttpContext();
        new HttpContextRequestOriginAccessor(new HttpContextAccessor { HttpContext = anonymous }).GetCurrentOrigin()
            .Channel.Should().Be(AuditChannel.System);
    }
}

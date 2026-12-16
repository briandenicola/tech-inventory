using System.Net;
using FluentAssertions;
using TechInventory.Application.Devices;
using TechInventory.Domain.Entities;
using TechInventory.Domain.Enums;
using TechInventory.Domain.ValueObjects;
using TechInventory.IntegrationTests.Helpers;

namespace TechInventory.IntegrationTests.Controllers;

// A device created through an API key was stored with its product URL twice,
// separated by a space: Uri.TryCreate escapes the space into the path and
// accepts it. It also accepts "javascript:" URLs, which the web client renders
// as a link. Writes now require one absolute http(s) URL with no whitespace.
public sealed class DeviceProductUrlTests(IntegrationTestFactory<DeviceProductUrlTests> factory)
    : ControllerTestBase<DeviceProductUrlTests>(factory), IClassFixture<IntegrationTestFactory<DeviceProductUrlTests>>
{
    private const string Doubled = "https://example.com/shaver https://example.com/shaver";

    public static TheoryData<string> InvalidUrls => new()
    {
        Doubled,
        "https://example.com/shaver\nhttps://example.com/shaver",
        "https://example.com/a\tb",
        "javascript:alert(1)",
        "data:text/html,<script>alert(1)</script>",
        "ftp://example.com/manual.pdf",
        "example.com/shaver",
    };

    [Theory]
    [MemberData(nameof(InvalidUrls))]
    public async Task CreateDevice_RejectsAnythingButOneHttpUrl(string productUrl)
    {
        await ResetDatabaseAsync();
        var references = await SeedDeviceReferenceDataAsync();
        using var client = CreateClient();

        var response = await client.PostAsync("/api/v1/devices", CreateJsonContent(CreateRequest(references, productUrl)));

        await AssertProductUrlRejectedAsync(response);
    }

    [Theory]
    [InlineData("https://example.com/shaver?ref=a%20b")]
    [InlineData("  http://example.com/shaver  ")]
    public async Task CreateDevice_AcceptsASingleHttpUrl(string productUrl)
    {
        await ResetDatabaseAsync();
        var references = await SeedDeviceReferenceDataAsync();
        using var client = CreateClient();

        var response = await client.PostAsync("/api/v1/devices", CreateJsonContent(CreateRequest(references, productUrl)));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await ReadJsonAsync<DeviceResponse>(response);
        created.ProductUrl.Should().Be(productUrl.Trim());
    }

    [Fact]
    public async Task UpdateDevice_RejectsADoubledUrl()
    {
        await ResetDatabaseAsync();
        var references = await SeedDeviceReferenceDataAsync();
        var device = CreateDevice(references, $"Device-{Guid.NewGuid():N}");
        await SeedAsync(entities: [device]);
        using var client = CreateClient();

        var response = await client.PutAsync(
            $"/api/v1/devices/{device.Id}",
            CreateJsonContent(CreateRequest(references, Doubled, device.Id)));

        await AssertProductUrlRejectedAsync(response);
    }

    // Rows stored before the rule still load, and can be repaired by an update.
    [Fact]
    public async Task ExistingDoubledUrl_StillLoadsAndCanBeCorrected()
    {
        await ResetDatabaseAsync();
        var references = await SeedDeviceReferenceDataAsync();
        var device = Device.Create(
            Guid.NewGuid(),
            references.Household,
            $"Legacy-{Guid.NewGuid():N}",
            references.Brand.Id,
            references.Category.Id,
            references.Owner.Id,
            references.Location.Id,
            currency: Currency.From("USD"),
            productUrl: Doubled);
        await SeedAsync(entities: [device]);
        using var client = CreateClient();

        var get = await client.GetAsync($"/api/v1/devices/{device.Id}");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync<DeviceResponse>(get)).ProductUrl.Should().Be(Doubled);

        var put = await client.PutAsync(
            $"/api/v1/devices/{device.Id}",
            CreateJsonContent(CreateRequest(references, "https://example.com/shaver", device.Id, device.Name)));

        await AssertUpdateResponseAsync<DeviceResponse>(
            put,
            () => client.GetAsync($"/api/v1/devices/{device.Id}"),
            updated => updated.ProductUrl.Should().Be("https://example.com/shaver"));
    }

    private static object CreateRequest(DeviceReferenceData references, string productUrl, Guid? id = null, string? name = null) => new
    {
        id,
        name = name ?? $"Device-{Guid.NewGuid():N}",
        brandId = references.Brand.Id,
        categoryId = references.Category.Id,
        ownerId = references.Owner.Id,
        locationId = references.Location.Id,
        currencyCode = "USD",
        status = DeviceStatus.Active,
        productUrl,
    };

    private static async Task AssertProductUrlRejectedAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await ReadValidationProblemDetailsAsync(response);
        problem.Errors.Keys.Should().Contain(key => string.Equals(key, "ProductUrl", StringComparison.OrdinalIgnoreCase));
    }
}

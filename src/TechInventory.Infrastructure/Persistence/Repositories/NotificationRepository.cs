using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TechInventory.Application.Abstractions.Repositories;
using TechInventory.Domain.Entities;
using TechInventory.Domain.Enums;

namespace TechInventory.Infrastructure.Persistence.Repositories;

public sealed class NotificationRepository(AppDbContext dbContext) : INotificationRepository
{
    private const string UnknownDeviceName = "Unknown device";

    private readonly AppDbContext _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));

    public async Task<IReadOnlyList<NotificationFeedEntry>> ListFeedAsync(CancellationToken cancellationToken)
    {
        // Filter in SQL (IX_AuditEvents_Channel_EntityType_Action); order in memory because
        // the SQLite provider cannot translate DateTimeOffset ordering (plan 008 §3).
        var events = await _dbContext.AuditEvents
            .AsNoTracking()
            .Where(entity =>
                (entity.Channel == AuditChannel.Api || entity.Channel == AuditChannel.Mcp)
                && entity.EntityType == nameof(Device)
                && (entity.Action == AuditAction.Created || entity.Action == AuditAction.Deleted))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (events.Count == 0)
        {
            return [];
        }

        var deviceIds = events
            .Select(entity => Guid.TryParse(entity.EntityId, out var id) ? id : (Guid?)null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        // Deletes are soft (Status = Disposed), so the row is normally still here.
        var deviceNames = await _dbContext.Devices
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(device => deviceIds.Contains(device.Id))
            .Select(device => new { device.Id, device.Name })
            .ToDictionaryAsync(device => device.Id, device => device.Name, cancellationToken)
            .ConfigureAwait(false);

        var selectors = events
            .Select(entity => entity.ApiKeySelector)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // Revocation is soft too, so revoked keys still resolve to a name.
        var keyNames = await _dbContext.ApiKeys
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(key => selectors.Contains(key.Selector))
            .Select(key => new { key.Selector, key.Name })
            .ToDictionaryAsync(key => key.Selector, key => key.Name, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        return events
            .OrderByDescending(entity => entity.Timestamp)
            .ThenByDescending(entity => entity.Id)
            .Select(entity =>
            {
                Guid? deviceId = Guid.TryParse(entity.EntityId, out var id) ? id : null;
                var name = deviceId.HasValue && deviceNames.TryGetValue(deviceId.Value, out var current)
                    ? current
                    : NameFromPayload(entity.Action == AuditAction.Deleted ? entity.BeforePayload : entity.AfterPayload)
                        ?? UnknownDeviceName;

                return new NotificationFeedEntry(
                    entity.Id,
                    entity.Timestamp,
                    entity.Action,
                    entity.Channel!.Value,
                    deviceId,
                    name,
                    entity.ApiKeySelector is not null && keyNames.TryGetValue(entity.ApiKeySelector, out var keyName)
                        ? keyName
                        : null);
            })
            .ToArray();
    }

    public Task<NotificationReadMarker?> GetMarkerAsync(string principalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalId);

        return _dbContext.NotificationReadMarkers
            .SingleOrDefaultAsync(marker => marker.PrincipalId == principalId, cancellationToken);
    }

    public async Task AddMarkerAsync(NotificationReadMarker marker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(marker);

        await _dbContext.NotificationReadMarkers.AddAsync(marker, cancellationToken).ConfigureAwait(false);
    }

    private static string? NameFromPayload(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("name", out var name)
                && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

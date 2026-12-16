using TechInventory.Domain.Entities;
using TechInventory.Domain.Enums;

namespace TechInventory.Application.Abstractions.Repositories;

/// <summary>Read model and read-marker store for the notification bell (spec 008).</summary>
public interface INotificationRepository
{
    /// <summary>
    /// Every <c>Device</c> audit event with <c>Action</c> Created or Deleted and
    /// <c>Channel</c> Api or Mcp, newest first, with device and API-key names resolved.
    /// </summary>
    Task<IReadOnlyList<NotificationFeedEntry>> ListFeedAsync(CancellationToken cancellationToken);

    Task<NotificationReadMarker?> GetMarkerAsync(string principalId, CancellationToken cancellationToken);

    Task AddMarkerAsync(NotificationReadMarker marker, CancellationToken cancellationToken);
}

public sealed record NotificationFeedEntry(
    Guid Id,
    DateTimeOffset OccurredAt,
    AuditAction Action,
    AuditChannel Channel,
    Guid? DeviceId,
    string DeviceName,
    string? ApiKeyName);

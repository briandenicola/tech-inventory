namespace TechInventory.Application.Notifications;

public sealed record NotificationResponse(
    Guid Id,
    DateTimeOffset OccurredAt,
    string Action,
    string Channel,
    Guid? DeviceId,
    string DeviceName,
    string? ApiKeyName,
    bool Unread);

public sealed record NotificationFeedResponse(
    IReadOnlyList<NotificationResponse> Items,
    int UnreadCount,
    DateTimeOffset? LastSeenAt,
    int TotalCount,
    int Page,
    int PageSize);

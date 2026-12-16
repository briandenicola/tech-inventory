using FluentValidation;
using MediatR;
using TechInventory.Application.Abstractions.Repositories;
using TechInventory.Application.Abstractions.Services;
using TechInventory.Application.Common.Results;
using TechInventory.Domain.Enums;

namespace TechInventory.Application.Notifications;

/// <summary>The caller's notification feed (spec 008 §5.1).</summary>
public sealed record ListNotificationsQuery(int Page = 1, int PageSize = 25)
    : IRequest<Result<NotificationFeedResponse>>;

public sealed class ListNotificationsQueryValidator : AbstractValidator<ListNotificationsQuery>
{
    public ListNotificationsQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 200);
    }
}

public sealed class ListNotificationsQueryHandler(
    INotificationRepository notificationRepository,
    ICurrentUserService currentUserService)
    : IRequestHandler<ListNotificationsQuery, Result<NotificationFeedResponse>>
{
    /// <summary>The badge shows "99+" past 99; counting further is wasted work.</summary>
    public const int UnreadCountCap = 100;

    public async Task<Result<NotificationFeedResponse>> Handle(ListNotificationsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var principalId = currentUserService.GetCurrentUserId();
        var marker = await notificationRepository.GetMarkerAsync(principalId, cancellationToken).ConfigureAwait(false);
        var lastSeenAt = marker?.LastSeenAt;

        var feed = await notificationRepository.ListFeedAsync(cancellationToken).ConfigureAwait(false);

        bool IsUnread(DateTimeOffset occurredAt) => lastSeenAt is null || occurredAt > lastSeenAt.Value;

        var unreadCount = Math.Min(feed.Count(entry => IsUnread(entry.OccurredAt)), UnreadCountCap);
        var items = feed
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(entry => new NotificationResponse(
                entry.Id,
                entry.OccurredAt,
                ToWire(entry.Action),
                ToWire(entry.Channel),
                entry.DeviceId,
                entry.DeviceName,
                entry.ApiKeyName,
                IsUnread(entry.OccurredAt)))
            .ToArray();

        return Result<NotificationFeedResponse>.Success(
            new NotificationFeedResponse(items, unreadCount, lastSeenAt, feed.Count, request.Page, request.PageSize));
    }

    private static string ToWire(AuditAction action) => action switch
    {
        AuditAction.Created => "created",
        AuditAction.Deleted => "deleted",
        _ => action.ToString().ToLowerInvariant(),
    };

    private static string ToWire(AuditChannel channel) => channel.ToString().ToLowerInvariant();
}

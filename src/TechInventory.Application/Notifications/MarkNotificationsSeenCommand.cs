using FluentValidation;
using MediatR;
using TechInventory.Application.Abstractions.Persistence;
using TechInventory.Application.Abstractions.Repositories;
using TechInventory.Application.Abstractions.Services;
using TechInventory.Application.Common.Results;
using TechInventory.Domain.Entities;

namespace TechInventory.Application.Notifications;

/// <summary>
/// Moves the caller's read marker forward to <paramref name="SeenThrough"/> (spec 008 §5.2).
/// Not <c>IAuditable</c>: reading notifications is not an inventory mutation.
/// </summary>
/// <param name="SeenThrough">The <c>occurredAt</c> of the newest notification the client displayed.</param>
public sealed record MarkNotificationsSeenCommand(DateTimeOffset SeenThrough) : IRequest<Result>;

public sealed class MarkNotificationsSeenCommandValidator : AbstractValidator<MarkNotificationsSeenCommand>
{
    /// <summary>Tolerates client/server clock skew without letting a client mark the future as seen.</summary>
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    public MarkNotificationsSeenCommandValidator(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        RuleFor(command => command.SeenThrough)
            .NotEqual(default(DateTimeOffset))
            .WithMessage("SeenThrough is required.")
            .Must(seenThrough => seenThrough <= timeProvider.GetUtcNow() + FutureTolerance)
            .WithMessage("SeenThrough cannot be in the future.");
    }
}

public sealed class MarkNotificationsSeenCommandHandler(
    INotificationRepository notificationRepository,
    ICurrentUserService currentUserService,
    IUnitOfWork unitOfWork)
    : IRequestHandler<MarkNotificationsSeenCommand, Result>
{
    public async Task<Result> Handle(MarkNotificationsSeenCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var principalId = currentUserService.GetCurrentUserId();
        var marker = await notificationRepository.GetMarkerAsync(principalId, cancellationToken).ConfigureAwait(false);

        if (marker is null)
        {
            await notificationRepository
                .AddMarkerAsync(new NotificationReadMarker(Guid.NewGuid(), principalId, request.SeenThrough), cancellationToken)
                .ConfigureAwait(false);
        }
        else if (!marker.AdvanceTo(request.SeenThrough, principalId))
        {
            return Result.Success();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }
}

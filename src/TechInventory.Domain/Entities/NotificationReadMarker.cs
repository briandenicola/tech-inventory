using TechInventory.Domain.Primitives;

namespace TechInventory.Domain.Entities;

/// <summary>
/// The point up to which one signed-in principal has seen the notification feed
/// (spec 008 §4.3). One row per principal; the marker only ever moves forward.
/// </summary>
public sealed class NotificationReadMarker : AggregateRoot
{
    public const int PrincipalIdMaxLength = 256;

    // EF Core materialization.
    private NotificationReadMarker()
        : base(Guid.NewGuid())
    {
        PrincipalId = null!;
    }

    public NotificationReadMarker(Guid id, string principalId, DateTimeOffset lastSeenAt)
        : base(id)
    {
        PrincipalId = Guard.AgainstNullOrWhiteSpace(principalId, nameof(principalId), PrincipalIdMaxLength);
        LastSeenAt = ValidateTimestamp(lastSeenAt);
    }

    /// <summary>The value <c>ICurrentUserService.GetCurrentUserId()</c> returns for the principal.</summary>
    public string PrincipalId { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>Moves the marker to <paramref name="seenThrough"/> unless it is already later.</summary>
    /// <returns><see langword="true"/> when the marker moved.</returns>
    public bool AdvanceTo(DateTimeOffset seenThrough, string? modifiedBy = null)
    {
        ValidateTimestamp(seenThrough);
        if (seenThrough <= LastSeenAt)
        {
            return false;
        }

        LastSeenAt = seenThrough;
        Touch(modifiedBy);
        return true;
    }

    private static DateTimeOffset ValidateTimestamp(DateTimeOffset value)
    {
        if (value == default)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "timestamp must be provided.");
        }

        return value;
    }
}

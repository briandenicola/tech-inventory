using FluentAssertions;
using TechInventory.Domain.Entities;

namespace TechInventory.UnitTests.Domain;

/// <summary>Spec 008 §5.2 / AC-8: the read marker never moves backwards.</summary>
public sealed class NotificationReadMarkerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AdvanceTo_LaterTimestamp_MovesTheMarker()
    {
        var marker = new NotificationReadMarker(Guid.NewGuid(), "owner-1", T0);

        marker.AdvanceTo(T0.AddMinutes(5), "owner-1").Should().BeTrue();

        marker.LastSeenAt.Should().Be(T0.AddMinutes(5));
        marker.ModifiedBy.Should().Be("owner-1");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void AdvanceTo_SameOrEarlierTimestamp_IsANoOp(int minutes)
    {
        var marker = new NotificationReadMarker(Guid.NewGuid(), "owner-1", T0);

        marker.AdvanceTo(T0.AddMinutes(minutes)).Should().BeFalse();

        marker.LastSeenAt.Should().Be(T0);
    }

    [Fact]
    public void Construction_RequiresPrincipalAndTimestamp()
    {
        ((Action)(() => _ = new NotificationReadMarker(Guid.NewGuid(), " ", T0))).Should().Throw<ArgumentException>();
        ((Action)(() => _ = new NotificationReadMarker(Guid.NewGuid(), "owner-1", default))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => _ = new NotificationReadMarker(Guid.NewGuid(), new string('x', 257), T0))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AdvanceTo_DefaultTimestamp_Throws()
    {
        var marker = new NotificationReadMarker(Guid.NewGuid(), "owner-1", T0);

        ((Action)(() => marker.AdvanceTo(default))).Should().Throw<ArgumentOutOfRangeException>();
    }
}

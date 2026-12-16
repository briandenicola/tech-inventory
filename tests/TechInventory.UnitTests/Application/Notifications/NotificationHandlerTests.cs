using FluentAssertions;
using NSubstitute;
using TechInventory.Application.Abstractions.Persistence;
using TechInventory.Application.Abstractions.Repositories;
using TechInventory.Application.Abstractions.Services;
using TechInventory.Application.Notifications;
using TechInventory.Domain.Entities;
using TechInventory.Domain.Enums;

namespace TechInventory.UnitTests.Application.Notifications;

/// <summary>Spec 008 §5: unread computation, paging, and marker updates.</summary>
public sealed class NotificationHandlerTests
{
    private const string Principal = "owner-1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly INotificationRepository _repository = Substitute.For<INotificationRepository>();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    public NotificationHandlerTests()
    {
        _currentUser.GetCurrentUserId().Returns(Principal);
    }

    private static NotificationFeedEntry Entry(int minutesAfterT0, AuditAction action = AuditAction.Created)
        => new(Guid.NewGuid(), T0.AddMinutes(minutesAfterT0), action, AuditChannel.Api, Guid.NewGuid(), $"Device {minutesAfterT0}", "home-assistant");

    private void GivenFeed(params NotificationFeedEntry[] entries)
        => _repository.ListFeedAsync(Arg.Any<CancellationToken>()).Returns(entries.OrderByDescending(entry => entry.OccurredAt).ToArray());

    private void GivenMarker(DateTimeOffset? lastSeenAt)
        => _repository.GetMarkerAsync(Principal, Arg.Any<CancellationToken>())
            .Returns(lastSeenAt is null ? null : new NotificationReadMarker(Guid.NewGuid(), Principal, lastSeenAt.Value));

    [Fact]
    public async Task List_WithoutMarker_EverythingIsUnread()
    {
        GivenFeed(Entry(1), Entry(2));
        GivenMarker(null);

        var result = await new ListNotificationsQueryHandler(_repository, _currentUser).Handle(new ListNotificationsQuery(), default);

        result.Value!.UnreadCount.Should().Be(2);
        result.Value.LastSeenAt.Should().BeNull();
        result.Value.Items.Should().OnlyContain(item => item.Unread);
    }

    [Fact]
    public async Task List_WithMarker_OnlyLaterEventsAreUnread()
    {
        GivenFeed(Entry(1), Entry(2, AuditAction.Deleted), Entry(3));
        GivenMarker(T0.AddMinutes(2));

        var result = await new ListNotificationsQueryHandler(_repository, _currentUser).Handle(new ListNotificationsQuery(), default);

        result.Value!.UnreadCount.Should().Be(1);
        result.Value.Items.Select(item => item.Unread).Should().Equal(true, false, false);
        result.Value.Items[1].Action.Should().Be("deleted");
        result.Value.Items[0].Channel.Should().Be("api");
    }

    [Fact]
    public async Task List_PagesNewestFirst()
    {
        GivenFeed(Enumerable.Range(1, 30).Select(minute => Entry(minute)).ToArray());
        GivenMarker(null);

        var result = await new ListNotificationsQueryHandler(_repository, _currentUser).Handle(new ListNotificationsQuery(2, 25), default);

        result.Value!.TotalCount.Should().Be(30);
        result.Value.Items.Should().HaveCount(5);
        result.Value.Items[0].DeviceName.Should().Be("Device 5");
    }

    [Fact]
    public async Task List_CapsTheUnreadCount()
    {
        GivenFeed(Enumerable.Range(1, ListNotificationsQueryHandler.UnreadCountCap + 20).Select(minute => Entry(minute)).ToArray());
        GivenMarker(null);

        var result = await new ListNotificationsQueryHandler(_repository, _currentUser).Handle(new ListNotificationsQuery(), default);

        result.Value!.UnreadCount.Should().Be(ListNotificationsQueryHandler.UnreadCountCap);
    }

    [Fact]
    public async Task MarkSeen_WithoutMarker_CreatesOne()
    {
        GivenMarker(null);

        var result = await new MarkNotificationsSeenCommandHandler(_repository, _currentUser, _unitOfWork)
            .Handle(new MarkNotificationsSeenCommand(T0), default);

        result.IsSuccess.Should().BeTrue();
        await _repository.Received(1).AddMarkerAsync(
            Arg.Is<NotificationReadMarker>(marker => marker.PrincipalId == Principal && marker.LastSeenAt == T0),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MarkSeen_EarlierThanMarker_DoesNotSave()
    {
        GivenMarker(T0);

        var result = await new MarkNotificationsSeenCommandHandler(_repository, _currentUser, _unitOfWork)
            .Handle(new MarkNotificationsSeenCommand(T0.AddMinutes(-1)), default);

        result.IsSuccess.Should().BeTrue();
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(4, true)]
    [InlineData(6, false)]
    public void Validator_RejectsTimestampsBeyondTheFutureTolerance(int minutesAhead, bool valid)
    {
        var clock = new FixedTimeProvider(T0);
        var validator = new MarkNotificationsSeenCommandValidator(clock);

        validator.Validate(new MarkNotificationsSeenCommand(T0.AddMinutes(minutesAhead))).IsValid.Should().Be(valid);
    }

    [Fact]
    public void Validator_RejectsDefaultTimestamp()
    {
        var validator = new MarkNotificationsSeenCommandValidator(new FixedTimeProvider(T0));

        validator.Validate(new MarkNotificationsSeenCommand(default)).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, 25, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 201, false)]
    [InlineData(1, 200, true)]
    public void ListValidator_EnforcesPagingBounds(int page, int pageSize, bool valid)
    {
        new ListNotificationsQueryValidator().Validate(new ListNotificationsQuery(page, pageSize)).IsValid.Should().Be(valid);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

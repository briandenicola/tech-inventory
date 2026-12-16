using FluentAssertions;
using TechInventory.Domain.Entities;
using TechInventory.Domain.Enums;

namespace TechInventory.UnitTests.Domain;

/// <summary>Spec 008 §4.1: channel and API-key selector invariants on <see cref="AuditEvent"/>.</summary>
public sealed class AuditEventChannelTests
{
    private static AuditEvent Create(AuditChannel? channel, string? selector)
        => new(Guid.NewGuid(), "owner-1", "Device", Guid.NewGuid().ToString(), AuditAction.Created, "null", "{}", channel, selector);

    [Theory]
    [InlineData(AuditChannel.Api)]
    [InlineData(AuditChannel.Mcp)]
    public void ApiKeyChannels_RecordTheSelector(AuditChannel channel)
    {
        var auditEvent = Create(channel, "abc123");

        auditEvent.Channel.Should().Be(channel);
        auditEvent.ApiKeySelector.Should().Be("abc123");
    }

    [Theory]
    [InlineData(AuditChannel.Api, null)]
    [InlineData(AuditChannel.Mcp, " ")]
    public void ApiKeyChannels_RequireASelector(AuditChannel channel, string? selector)
    {
        var act = () => Create(channel, selector);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(AuditChannel.Ui)]
    [InlineData(AuditChannel.System)]
    [InlineData(null)]
    public void NonApiKeyChannels_RejectASelector(AuditChannel? channel)
    {
        var act = () => Create(channel, "abc123");

        act.Should().Throw<ArgumentException>().WithParameterName("apiKeySelector");
    }

    [Fact]
    public void LegacyConstruction_HasNoChannel()
    {
        var auditEvent = new AuditEvent(Guid.NewGuid(), "owner-1", "Device", "id", AuditAction.Updated, "null", "{}");

        auditEvent.Channel.Should().BeNull();
        auditEvent.ApiKeySelector.Should().BeNull();
    }

    [Fact]
    public void UndefinedChannel_IsRejected()
    {
        var act = () => Create((AuditChannel)99, null);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("channel");
    }

    [Fact]
    public void OverlongSelector_IsRejected()
    {
        var act = () => Create(AuditChannel.Api, new string('a', AuditEvent.ApiKeySelectorMaxLength + 1));

        act.Should().Throw<ArgumentException>();
    }
}

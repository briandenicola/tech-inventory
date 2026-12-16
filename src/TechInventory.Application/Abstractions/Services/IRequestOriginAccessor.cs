using TechInventory.Domain.Enums;

namespace TechInventory.Application.Abstractions.Services;

/// <summary>
/// How the current request reached the application (spec 008 §4.2): an interactive
/// session, an API key over REST or MCP, or no request at all.
/// </summary>
public interface IRequestOriginAccessor
{
    RequestOrigin GetCurrentOrigin();
}

/// <param name="Channel">The channel to stamp on audit events.</param>
/// <param name="ApiKeySelector">The API key's selector when <paramref name="Channel"/> is Api or Mcp; otherwise null.</param>
public sealed record RequestOrigin(AuditChannel Channel, string? ApiKeySelector)
{
    public static RequestOrigin System { get; } = new(AuditChannel.System, null);
}

namespace TechInventory.Domain.Enums;

/// <summary>
/// How a mutation reached the API (spec 008 §4.1). Recorded on every new
/// <see cref="Entities.AuditEvent"/>; rows written before spec 008 carry no channel.
/// </summary>
public enum AuditChannel
{
    /// <summary>An interactive (Entra or Local bearer) session.</summary>
    Ui = 1,

    /// <summary>An API-key request to the REST API.</summary>
    Api = 2,

    /// <summary>An API-key request through the MCP endpoint.</summary>
    Mcp = 3,

    /// <summary>No authenticated request: startup, seeding, background work.</summary>
    System = 4,
}

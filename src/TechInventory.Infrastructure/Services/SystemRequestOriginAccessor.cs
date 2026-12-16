using TechInventory.Application.Abstractions.Services;

namespace TechInventory.Infrastructure.Services;

/// <summary>Default outside an HTTP request: seeding, startup and background work.</summary>
public sealed class SystemRequestOriginAccessor : IRequestOriginAccessor
{
    public RequestOrigin GetCurrentOrigin() => RequestOrigin.System;
}

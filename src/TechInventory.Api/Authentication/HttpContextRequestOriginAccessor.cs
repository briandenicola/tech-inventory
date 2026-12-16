using Microsoft.AspNetCore.Http;
using TechInventory.Application.Abstractions.Services;
using TechInventory.Domain.Enums;

namespace TechInventory.Api.Authentication;

/// <summary>
/// Resolves the audit channel of the current request (spec 008 §4.2).
/// </summary>
/// <remarks>
/// An API key authenticates as its owning principal (<c>sub</c>/<c>oid</c> carry the
/// owner's id), so the actor alone cannot distinguish a key from a browser session.
/// Only <see cref="ApiKeyAuthenticationHandler"/> issues the selector claim, which makes
/// it the reliable signal.
/// </remarks>
public sealed class HttpContextRequestOriginAccessor(IHttpContextAccessor httpContextAccessor) : IRequestOriginAccessor
{
    private static readonly PathString McpPath = new("/api/mcp");

    public RequestOrigin GetCurrentOrigin()
    {
        var context = httpContextAccessor.HttpContext;
        var user = context?.User;
        if (context is null || user?.Identity?.IsAuthenticated != true)
        {
            return RequestOrigin.System;
        }

        var selector = user.FindFirst(ApiKeyAuthenticationHandler.SelectorClaimType)?.Value;
        if (string.IsNullOrWhiteSpace(selector))
        {
            return new RequestOrigin(AuditChannel.Ui, null);
        }

        var channel = context.Request.Path.StartsWithSegments(McpPath, StringComparison.OrdinalIgnoreCase)
            ? AuditChannel.Mcp
            : AuditChannel.Api;

        return new RequestOrigin(channel, selector);
    }
}

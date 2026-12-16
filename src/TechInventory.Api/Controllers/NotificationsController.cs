using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TechInventory.Api.Authentication;
using TechInventory.Api.Common;
using TechInventory.Application.Notifications;

namespace TechInventory.Api.Controllers;

/// <summary>
/// The notification bell feed: devices created or deleted through an API key or MCP
/// (spec 008 §5).
/// </summary>
/// <remarks>
/// Admin-only because the feed is derived from the audit log, which constitution §5.7
/// restricts to Admin. Bearer-only: the bell is a UI feature, so API keys are refused.
/// </remarks>
[ApiController]
[Authorize(Policy = AuthorizationPolicies.Admin)]
[RejectApiKeyAuthentication]
[Route("api/v1/notifications")]
public sealed class NotificationsController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(NotificationFeedResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<NotificationFeedResponse>> GetNotifications(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
        => this.OkResult(await sender.Send(new ListNotificationsQuery(page, pageSize), cancellationToken));

    /// <summary>Marks every notification up to <c>seenThrough</c> as read for the caller.</summary>
    [HttpPost("seen")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> MarkSeen(
        [FromBody] MarkNotificationsSeenRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return this.NoContentResult(await sender.Send(new MarkNotificationsSeenCommand(request.SeenThrough), cancellationToken));
    }
}

/// <param name="SeenThrough">The <c>occurredAt</c> of the newest notification the client displayed.</param>
public sealed record MarkNotificationsSeenRequest(DateTimeOffset SeenThrough);

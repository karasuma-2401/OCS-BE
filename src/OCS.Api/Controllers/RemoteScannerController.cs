using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Extensions;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Pos;

namespace OCS.Api.Controllers;

/// <summary>Quản lý phiên quét barcode từ xa giữa điện thoại và màn hình máy tính.</summary>
[ApiController]
[Route("api/remote-scanner")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RemoteScannerController(IRemoteScannerSessionService sessionService) : ControllerBase
{
    [HttpPost("sessions")]
    [Authorize(Policy = AuthorizationPolicies.ShopAccess)]
    [ProducesResponseType(typeof(RemoteScannerSessionCreatedDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateSession(CancellationToken cancellationToken)
    {
        if (Actor() is not Guid actor)
        {
            return Unauthorized();
        }

        var result = await sessionService.CreateSessionAsync(actor, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpGet("sessions/{sessionId}/events")]
    [Authorize(Policy = AuthorizationPolicies.ShopAccess)]
    [ProducesResponseType(typeof(RemoteScannerEventsResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> WaitForEvents(
        string sessionId,
        [FromQuery] long afterSeq = 0,
        [FromQuery] bool? knownConnected = null,
        CancellationToken cancellationToken = default)
    {
        if (Actor() is not Guid actor)
        {
            return Unauthorized();
        }

        var result = await sessionService.WaitForEventsAsync(
            actor,
            sessionId,
            afterSeq,
            knownConnected,
            cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpDelete("sessions/{sessionId}")]
    [Authorize(Policy = AuthorizationPolicies.ShopAccess)]
    public async Task<IActionResult> CloseSession(
        string sessionId,
        CancellationToken cancellationToken)
    {
        if (Actor() is not Guid actor)
        {
            return Unauthorized();
        }

        var result = await sessionService.CloseSessionAsync(actor, sessionId, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpPost("sessions/{sessionId}/connect")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ConnectRemoteScannerResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConnectPhone(
        string sessionId,
        [FromBody] ConnectRemoteScannerRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sessionService.ConnectPhoneAsync(sessionId, request, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpPost("sessions/{sessionId}/scans")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PushRemoteScanResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> PushScan(
        string sessionId,
        [FromBody] PushRemoteScanRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sessionService.PushScanAsync(sessionId, request, cancellationToken);
        return result.ToActionResult(this);
    }

    [HttpPost("sessions/{sessionId}/disconnect")]
    [AllowAnonymous]
    public async Task<IActionResult> DisconnectPhone(
        string sessionId,
        [FromBody] DisconnectRemoteScannerRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sessionService.DisconnectPhoneAsync(sessionId, request, cancellationToken);
        return result.ToActionResult(this);
    }

    private Guid? Actor() =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty
            ? id
            : null;
}

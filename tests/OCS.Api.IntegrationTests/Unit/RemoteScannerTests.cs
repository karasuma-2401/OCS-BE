using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OCS.Api.Authorization;
using OCS.Api.Controllers;
using OCS.Api.Models.Pos;
using OCS.Api.Services;

namespace OCS.Api.IntegrationTests;

public sealed class RemoteScannerTests
{
    [Fact]
    public async Task FullRemoteScanLifecyclePairsConnectsDeduplicatesAndIsolatesOwner()
    {
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var service = new RemoteScannerSessionService(cache, TimeProvider.System);
        var ownerId = Guid.NewGuid();
        var otherStaffId = Guid.NewGuid();

        // 1. PC creates a session
        var created = await service.CreateSessionAsync(ownerId, CancellationToken.None);
        Assert.True(created.IsSuccess);
        var session = created.Data!;
        Assert.NotEmpty(session.SessionId);
        Assert.NotEmpty(session.PairToken);
        Assert.Equal(6, session.PairCode.Length);

        // 2. Wrong pair token is rejected
        var wrongConnect = await service.ConnectPhoneAsync(
            session.SessionId,
            new ConnectRemoteScannerRequest("invalid-token", "iPhone"),
            CancellationToken.None);
        Assert.False(wrongConnect.IsSuccess);
        Assert.Equal("REMOTE_SCANNER.INVALID_PAIR_TOKEN", wrongConnect.Error!.Code);

        // 3. Phone connects with valid pair token
        var connected = await service.ConnectPhoneAsync(
            session.SessionId,
            new ConnectRemoteScannerRequest(session.PairToken, "iPhone"),
            CancellationToken.None);
        Assert.True(connected.IsSuccess);
        Assert.True(connected.Data!.Connected);

        // 4. Phone pushes scans (including duplicate ClientScanId)
        var scan1 = await service.PushScanAsync(
            session.SessionId,
            new PushRemoteScanRequest(session.PairToken, "OCS-123456-0001", "scan-1"),
            CancellationToken.None);
        Assert.True(scan1.IsSuccess);
        Assert.Equal(1, scan1.Data!.Seq);

        var duplicateRetry = await service.PushScanAsync(
            session.SessionId,
            new PushRemoteScanRequest(session.PairToken, "OCS-123456-0001", "scan-1"),
            CancellationToken.None);
        Assert.True(duplicateRetry.IsSuccess);
        Assert.Equal(1, duplicateRetry.Data!.Seq);

        var scan2 = await service.PushScanAsync(
            session.SessionId,
            new PushRemoteScanRequest(session.PairToken, "OCS-123456-0002", "scan-2"),
            CancellationToken.None);
        Assert.True(scan2.IsSuccess);
        Assert.Equal(2, scan2.Data!.Seq);

        // 5. Other staff cannot read or close someone else's session
        var forbiddenRead = await service.WaitForEventsAsync(
            otherStaffId,
            session.SessionId,
            0,
            null,
            CancellationToken.None);
        Assert.False(forbiddenRead.IsSuccess);
        Assert.Equal("REMOTE_SCANNER.FORBIDDEN", forbiddenRead.Error!.Code);

        // 6. Owner reads all queued scan events immediately
        var eventsResult = await service.WaitForEventsAsync(
            ownerId,
            session.SessionId,
            0,
            null,
            CancellationToken.None);
        Assert.True(eventsResult.IsSuccess);
        var events = eventsResult.Data!;
        Assert.True(events.PhoneConnected);
        Assert.Equal("iPhone", events.PhoneLabel);
        Assert.Equal(2, events.LatestSeq);
        Assert.Equal(2, events.Events.Count);
        Assert.Equal(["OCS-123456-0001", "OCS-123456-0002"], events.Events.Select(e => e.Barcode).ToArray());

        // 7. Long-poll wakes up immediately when a new scan arrives
        using var pollCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var waitingTask = service.WaitForEventsAsync(ownerId, session.SessionId, 2, true, pollCts.Token);
        await Task.Delay(50);
        var scan3 = await service.PushScanAsync(
            session.SessionId,
            new PushRemoteScanRequest(session.PairToken, "OCS-123456-0003", "scan-3"),
            CancellationToken.None);
        Assert.True(scan3.IsSuccess);

        var woke = await waitingTask;
        Assert.True(woke.IsSuccess);
        var thirdEvent = Assert.Single(woke.Data!.Events);
        Assert.Equal("OCS-123456-0003", thirdEvent.Barcode);
        Assert.Equal(3, thirdEvent.Seq);

        // 8. Phone disconnects and owner closes session
        var disconnected = await service.DisconnectPhoneAsync(
            session.SessionId,
            new DisconnectRemoteScannerRequest(session.PairToken),
            CancellationToken.None);
        Assert.True(disconnected.IsSuccess);

        var closed = await service.CloseSessionAsync(ownerId, session.SessionId, CancellationToken.None);
        Assert.True(closed.IsSuccess);

        var afterClose = await service.WaitForEventsAsync(ownerId, session.SessionId, 0, null, CancellationToken.None);
        Assert.False(afterClose.IsSuccess);
        Assert.Equal("REMOTE_SCANNER.NOT_FOUND", afterClose.Error!.Code);
    }

    [Fact]
    public async Task ControllerEnforcesAuthAttributesAndMapsEndpoints()
    {
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var service = new RemoteScannerSessionService(cache, TimeProvider.System);
        var actorId = Guid.NewGuid();
        var controller = new RemoteScannerController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, actorId.ToString()),
                        new Claim(ClaimTypes.Role, "Staff"),
                    ], "Test"))
                }
            }
        };

        var createMethod = typeof(RemoteScannerController).GetMethod(nameof(RemoteScannerController.CreateSession))!;
        var authAttr = Assert.Single(createMethod.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>());
        Assert.Equal(AuthorizationPolicies.ShopAccess, authAttr.Policy);

        var pushMethod = typeof(RemoteScannerController).GetMethod(nameof(RemoteScannerController.PushScan))!;
        Assert.NotEmpty(pushMethod.GetCustomAttributes(typeof(AllowAnonymousAttribute), false));

        var created = Assert.IsType<OkObjectResult>(await controller.CreateSession(CancellationToken.None));
        var dto = Assert.IsType<RemoteScannerSessionCreatedDto>(created.Value);

        var connectRes = await controller.ConnectPhone(
            dto.SessionId,
            new ConnectRemoteScannerRequest(dto.PairToken, "Android"),
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(connectRes);

        var pushRes = await controller.PushScan(
            dto.SessionId,
            new PushRemoteScanRequest(dto.PairToken, "BO-261228-0001"),
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(pushRes);

        var eventsRes = await controller.WaitForEvents(dto.SessionId, 0, null, CancellationToken.None);
        var okEvents = Assert.IsType<OkObjectResult>(eventsRes);
        var payload = Assert.IsType<RemoteScannerEventsResponseDto>(okEvents.Value);
        Assert.Single(payload.Events);
        Assert.Equal("BO-261228-0001", payload.Events[0].Barcode);
    }
}

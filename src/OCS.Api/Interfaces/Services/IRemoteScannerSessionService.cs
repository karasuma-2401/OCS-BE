using OCS.Api.Common;
using OCS.Api.Models.Pos;

namespace OCS.Api.Interfaces.Services;

public interface IRemoteScannerSessionService
{
    Task<Result<RemoteScannerSessionCreatedDto>> CreateSessionAsync(
        Guid ownerAccountId,
        CancellationToken cancellationToken);

    Task<Result<RemoteScannerEventsResponseDto>> WaitForEventsAsync(
        Guid ownerAccountId,
        string sessionId,
        long afterSeq,
        bool? knownConnected,
        CancellationToken cancellationToken);

    Task<Result<bool>> CloseSessionAsync(
        Guid ownerAccountId,
        string sessionId,
        CancellationToken cancellationToken);

    Task<Result<ConnectRemoteScannerResponseDto>> ConnectPhoneAsync(
        string sessionId,
        ConnectRemoteScannerRequest request,
        CancellationToken cancellationToken);

    Task<Result<PushRemoteScanResponseDto>> PushScanAsync(
        string sessionId,
        PushRemoteScanRequest request,
        CancellationToken cancellationToken);

    Task<Result<bool>> DisconnectPhoneAsync(
        string sessionId,
        DisconnectRemoteScannerRequest request,
        CancellationToken cancellationToken);
}

namespace OCS.Api.Models.Pos;

public sealed record RemoteScannerSessionCreatedDto(
    string SessionId,
    string PairCode,
    string PairToken,
    DateTimeOffset ExpiresAt);

public sealed record RemoteScannerScanEventDto(
    long Seq,
    string Barcode,
    DateTimeOffset ScannedAt);

public sealed record RemoteScannerEventsResponseDto(
    string SessionId,
    string PairCode,
    bool PhoneConnected,
    string? PhoneLabel,
    DateTimeOffset? LastPhoneSeenAt,
    DateTimeOffset ExpiresAt,
    long LatestSeq,
    IReadOnlyList<RemoteScannerScanEventDto> Events);

public sealed record ConnectRemoteScannerRequest(
    string PairToken,
    string? DeviceLabel = null);

public sealed record ConnectRemoteScannerResponseDto(
    string SessionId,
    string PairCode,
    DateTimeOffset ExpiresAt,
    bool Connected);

public sealed record PushRemoteScanRequest(
    string PairToken,
    string Barcode,
    string? ClientScanId = null);

public sealed record PushRemoteScanResponseDto(
    long Seq,
    string Barcode,
    DateTimeOffset ScannedAt);

public sealed record DisconnectRemoteScannerRequest(
    string PairToken);

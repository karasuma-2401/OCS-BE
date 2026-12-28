using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using OCS.Api.Common;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Pos;

namespace OCS.Api.Services;

public sealed class RemoteScannerSessionService(
    IDistributedCache cache,
    TimeProvider timeProvider) : IRemoteScannerSessionService
{
    private static readonly TimeSpan SessionTtl = TimeSpan.FromHours(4);
    private static readonly TimeSpan PhoneLivenessWindow = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan LongPollTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MultiInstanceCheckInterval = TimeSpan.FromMilliseconds(1200);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int MaxStoredEvents = 100;
    private const int MaxBarcodeLength = 128;

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _sessionLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, TaskCompletionSource<bool>>> _waiters = new(StringComparer.Ordinal);

    public async Task<Result<RemoteScannerSessionCreatedDto>> CreateSessionAsync(
        Guid ownerAccountId,
        CancellationToken cancellationToken)
    {
        if (ownerAccountId == Guid.Empty)
        {
            return Result.Failure<RemoteScannerSessionCreatedDto>(
                ApplicationError.Unauthorized("AUTH.UNAUTHORIZED", "Tài khoản không hợp lệ."));
        }

        var now = timeProvider.GetUtcNow();
        var sessionId = CreateUrlToken(16);
        var pairToken = CreateUrlToken(32);
        var pairCode = CreatePairCode(6);
        var expiresAt = now.Add(SessionTtl);

        var state = new StoredSessionState
        {
            SessionId = sessionId,
            PairCode = pairCode,
            PairTokenHash = HashToken(pairToken),
            OwnerAccountId = ownerAccountId,
            CreatedAt = now,
            ExpiresAt = expiresAt,
            PhoneConnected = false,
            NextSequence = 1,
            Events = []
        };

        await SaveStateAsync(state, cancellationToken);

        return Result.Success(new RemoteScannerSessionCreatedDto(
            SessionId: sessionId,
            PairCode: pairCode,
            PairToken: pairToken,
            ExpiresAt: expiresAt));
    }

    public async Task<Result<RemoteScannerEventsResponseDto>> WaitForEventsAsync(
        Guid ownerAccountId,
        string sessionId,
        long afterSeq,
        bool? knownConnected,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Result.Failure<RemoteScannerEventsResponseDto>(
                ApplicationError.Validation("REMOTE_SCANNER.INVALID_SESSION", "Mã phiên quét không hợp lệ."));
        }

        var initial = await ReadAndAuthorizeOwnerAsync(ownerAccountId, sessionId, cancellationToken);
        if (!initial.IsSuccess)
        {
            return Result.Failure<RemoteScannerEventsResponseDto>(initial.Error!);
        }

        var state = initial.Data!;
        var now = timeProvider.GetUtcNow();
        if (ShouldReturnImmediately(state, afterSeq, knownConnected, now))
        {
            return Result.Success(BuildEventsResponse(state, afterSeq, now));
        }

        var deadline = now.Add(LongPollTimeout);
        while (!cancellationToken.IsCancellationRequested)
        {
            now = timeProvider.GetUtcNow();
            var remaining = deadline - now;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var waitWindow = remaining < MultiInstanceCheckInterval ? remaining : MultiInstanceCheckInterval;
            await WaitForSignalAsync(sessionId, waitWindow, cancellationToken);

            var refreshed = await ReadAndAuthorizeOwnerAsync(ownerAccountId, sessionId, cancellationToken);
            if (!refreshed.IsSuccess)
            {
                return Result.Failure<RemoteScannerEventsResponseDto>(refreshed.Error!);
            }

            state = refreshed.Data!;
            now = timeProvider.GetUtcNow();
            if (ShouldReturnImmediately(state, afterSeq, knownConnected, now))
            {
                return Result.Success(BuildEventsResponse(state, afterSeq, now));
            }
        }

        return Result.Success(BuildEventsResponse(state, afterSeq, timeProvider.GetUtcNow()));
    }

    public async Task<Result<bool>> CloseSessionAsync(
        Guid ownerAccountId,
        string sessionId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return Result.Success(true);
        }

        var sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadStateAsync(sessionId, cancellationToken);
            if (state is null)
            {
                return Result.Success(true);
            }

            if (state.OwnerAccountId != ownerAccountId)
            {
                return Result.Failure<bool>(
                    ApplicationError.Forbidden("REMOTE_SCANNER.FORBIDDEN", "Bạn không có quyền đóng phiên quét này."));
            }

            await cache.RemoveAsync(CacheKey(sessionId), cancellationToken);
            SignalSessionWaiters(sessionId);
            return Result.Success(true);
        }
        finally
        {
            sessionLock.Release();
        }
    }

    public async Task<Result<ConnectRemoteScannerResponseDto>> ConnectPhoneAsync(
        string sessionId,
        ConnectRemoteScannerRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(request.PairToken))
        {
            return Result.Failure<ConnectRemoteScannerResponseDto>(
                ApplicationError.Unauthorized("REMOTE_SCANNER.INVALID_PAIR_TOKEN", "Liên kết ghép cặp không hợp lệ."));
        }

        var sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            var validated = await LoadAndValidatePhoneTokenAsync(sessionId, request.PairToken, cancellationToken);
            if (!validated.IsSuccess)
            {
                return Result.Failure<ConnectRemoteScannerResponseDto>(validated.Error!);
            }

            var state = validated.Data!;
            var now = timeProvider.GetUtcNow();
            state.PhoneConnected = true;
            state.LastPhoneSeenAt = now;
            if (!string.IsNullOrWhiteSpace(request.DeviceLabel))
            {
                state.PhoneLabel = request.DeviceLabel.Trim()[..Math.Min(request.DeviceLabel.Trim().Length, 64)];
            }
            state.ExpiresAt = now.Add(SessionTtl);

            await SaveStateAsync(state, cancellationToken);
            SignalSessionWaiters(sessionId);

            return Result.Success(new ConnectRemoteScannerResponseDto(
                SessionId: state.SessionId,
                PairCode: state.PairCode,
                ExpiresAt: state.ExpiresAt,
                Connected: true));
        }
        finally
        {
            sessionLock.Release();
        }
    }

    public async Task<Result<PushRemoteScanResponseDto>> PushScanAsync(
        string sessionId,
        PushRemoteScanRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(request.PairToken))
        {
            return Result.Failure<PushRemoteScanResponseDto>(
                ApplicationError.Unauthorized("REMOTE_SCANNER.INVALID_PAIR_TOKEN", "Liên kết ghép cặp không hợp lệ."));
        }

        var barcode = request.Barcode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(barcode) || barcode.Length > MaxBarcodeLength)
        {
            return Result.Failure<PushRemoteScanResponseDto>(
                ApplicationError.Validation("REMOTE_SCANNER.INVALID_BARCODE", "Mã barcode không hợp lệ."));
        }

        var clientScanId = string.IsNullOrWhiteSpace(request.ClientScanId) ? null : request.ClientScanId.Trim();

        var sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            var validated = await LoadAndValidatePhoneTokenAsync(sessionId, request.PairToken, cancellationToken);
            if (!validated.IsSuccess)
            {
                return Result.Failure<PushRemoteScanResponseDto>(validated.Error!);
            }

            var state = validated.Data!;
            var now = timeProvider.GetUtcNow();

            if (clientScanId is not null)
            {
                var duplicate = state.Events.FirstOrDefault(e =>
                    string.Equals(e.ClientScanId, clientScanId, StringComparison.Ordinal));
                if (duplicate is not null)
                {
                    state.PhoneConnected = true;
                    state.LastPhoneSeenAt = now;
                    await SaveStateAsync(state, cancellationToken);
                    return Result.Success(new PushRemoteScanResponseDto(
                        Seq: duplicate.Seq,
                        Barcode: duplicate.Barcode,
                        ScannedAt: duplicate.ScannedAt));
                }
            }

            var created = new StoredScanEvent
            {
                Seq = state.NextSequence++,
                Barcode = barcode,
                ClientScanId = clientScanId,
                ScannedAt = now
            };

            state.Events.Add(created);
            if (state.Events.Count > MaxStoredEvents)
            {
                state.Events.RemoveRange(0, state.Events.Count - MaxStoredEvents);
            }

            state.PhoneConnected = true;
            state.LastPhoneSeenAt = now;
            state.ExpiresAt = now.Add(SessionTtl);

            await SaveStateAsync(state, cancellationToken);
            SignalSessionWaiters(sessionId);

            return Result.Success(new PushRemoteScanResponseDto(
                Seq: created.Seq,
                Barcode: created.Barcode,
                ScannedAt: created.ScannedAt));
        }
        finally
        {
            sessionLock.Release();
        }
    }

    public async Task<Result<bool>> DisconnectPhoneAsync(
        string sessionId,
        DisconnectRemoteScannerRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(request.PairToken))
        {
            return Result.Success(true);
        }

        var sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            var validated = await LoadAndValidatePhoneTokenAsync(sessionId, request.PairToken, cancellationToken);
            if (!validated.IsSuccess)
            {
                return Result.Success(true);
            }

            var state = validated.Data!;
            state.PhoneConnected = false;
            await SaveStateAsync(state, cancellationToken);
            SignalSessionWaiters(sessionId);
            return Result.Success(true);
        }
        finally
        {
            sessionLock.Release();
        }
    }

    private async Task<Result<StoredSessionState>> ReadAndAuthorizeOwnerAsync(
        Guid ownerAccountId,
        string sessionId,
        CancellationToken cancellationToken)
    {
        var state = await LoadStateAsync(sessionId, cancellationToken);
        if (state is null || state.ExpiresAt <= timeProvider.GetUtcNow())
        {
            return Result.Failure<StoredSessionState>(
                ApplicationError.NotFound("REMOTE_SCANNER.NOT_FOUND", "Phiên quét từ xa không tồn tại hoặc đã hết hạn."));
        }

        if (state.OwnerAccountId != ownerAccountId)
        {
            return Result.Failure<StoredSessionState>(
                ApplicationError.Forbidden("REMOTE_SCANNER.FORBIDDEN", "Bạn không có quyền truy cập phiên quét này."));
        }

        return Result.Success(state);
    }

    private async Task<Result<StoredSessionState>> LoadAndValidatePhoneTokenAsync(
        string sessionId,
        string pairToken,
        CancellationToken cancellationToken)
    {
        var state = await LoadStateAsync(sessionId, cancellationToken);
        if (state is null || state.ExpiresAt <= timeProvider.GetUtcNow())
        {
            return Result.Failure<StoredSessionState>(
                ApplicationError.NotFound("REMOTE_SCANNER.NOT_FOUND", "Phiên quét đã hết hạn hoặc bị đóng trên máy tính. Vui lòng quét lại mã QR mới."));
        }

        var candidateHash = HashToken(pairToken);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(candidateHash),
                Encoding.UTF8.GetBytes(state.PairTokenHash)))
        {
            return Result.Failure<StoredSessionState>(
                ApplicationError.Unauthorized("REMOTE_SCANNER.INVALID_PAIR_TOKEN", "Mã ghép cặp không hợp lệ."));
        }

        return Result.Success(state);
    }

    private static bool ShouldReturnImmediately(
        StoredSessionState state,
        long afterSeq,
        bool? knownConnected,
        DateTimeOffset now)
    {
        if (state.Events.Any(e => e.Seq > afterSeq))
        {
            return true;
        }

        var effectiveConnected = IsPhoneAlive(state, now);
        return knownConnected.HasValue && knownConnected.Value != effectiveConnected;
    }

    private static RemoteScannerEventsResponseDto BuildEventsResponse(
        StoredSessionState state,
        long afterSeq,
        DateTimeOffset now)
    {
        var events = state.Events
            .Where(e => e.Seq > afterSeq)
            .Select(e => new RemoteScannerScanEventDto(e.Seq, e.Barcode, e.ScannedAt))
            .ToArray();

        var latestSeq = state.Events.Count > 0
            ? state.Events[^1].Seq
            : Math.Max(0, state.NextSequence - 1);

        return new RemoteScannerEventsResponseDto(
            SessionId: state.SessionId,
            PairCode: state.PairCode,
            PhoneConnected: IsPhoneAlive(state, now),
            PhoneLabel: state.PhoneLabel,
            LastPhoneSeenAt: state.LastPhoneSeenAt,
            ExpiresAt: state.ExpiresAt,
            LatestSeq: latestSeq,
            Events: events);
    }

    private static bool IsPhoneAlive(StoredSessionState state, DateTimeOffset now) =>
        state.PhoneConnected &&
        state.LastPhoneSeenAt is { } seenAt &&
        (now - seenAt) <= PhoneLivenessWindow;

    private async Task WaitForSignalAsync(
        string sessionId,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var waiterId = Guid.NewGuid();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionWaiters = _waiters.GetOrAdd(sessionId, _ => new ConcurrentDictionary<Guid, TaskCompletionSource<bool>>());
        sessionWaiters[waiterId] = tcs;

        try
        {
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout, delayCts.Token));
            if (completed == tcs.Task)
            {
                delayCts.Cancel();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Timeout elapsed naturally.
        }
        finally
        {
            if (_waiters.TryGetValue(sessionId, out var map))
            {
                map.TryRemove(waiterId, out _);
                if (map.IsEmpty)
                {
                    _waiters.TryRemove(sessionId, out _);
                }
            }
        }
    }

    private void SignalSessionWaiters(string sessionId)
    {
        if (!_waiters.TryGetValue(sessionId, out var map))
        {
            return;
        }

        foreach (var entry in map.Values)
        {
            entry.TrySetResult(true);
        }
    }

    private async Task<StoredSessionState?> LoadStateAsync(string sessionId, CancellationToken cancellationToken)
    {
        var raw = await cache.GetStringAsync(CacheKey(sessionId), cancellationToken);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return JsonSerializer.Deserialize<StoredSessionState>(raw, JsonOptions);
    }

    private Task SaveStateAsync(StoredSessionState state, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(state, JsonOptions);
        return cache.SetStringAsync(
            CacheKey(state.SessionId),
            json,
            new DistributedCacheEntryOptions { AbsoluteExpiration = state.ExpiresAt },
            cancellationToken);
    }

    private static string CacheKey(string sessionId) => $"remote-scanner:session:{sessionId}";

    private static string CreateUrlToken(int byteCount)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteCount);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string CreatePairCode(int length)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<char> chars = stackalloc char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }
        return new string(chars);
    }

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }

    private sealed class StoredSessionState
    {
        public string SessionId { get; set; } = string.Empty;
        public string PairCode { get; set; } = string.Empty;
        public string PairTokenHash { get; set; } = string.Empty;
        public Guid OwnerAccountId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public bool PhoneConnected { get; set; }
        public string? PhoneLabel { get; set; }
        public DateTimeOffset? LastPhoneSeenAt { get; set; }
        public long NextSequence { get; set; }
        public List<StoredScanEvent> Events { get; set; } = [];
    }

    private sealed class StoredScanEvent
    {
        public long Seq { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public string? ClientScanId { get; set; }
        public DateTimeOffset ScannedAt { get; set; }
    }
}

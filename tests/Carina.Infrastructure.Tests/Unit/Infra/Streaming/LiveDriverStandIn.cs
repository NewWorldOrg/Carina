using System.IO.Pipelines;

using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

internal sealed class LiveDriverStandIn : IDriverClient
{
    private readonly Lock gate = new();

    private readonly Pipe pipe = new();

    public const string DeviceId = "adapter3";

    public List<StartSessionRequest> Started { get; } = [];

    public List<(SessionId Session, string Reason)> Stopped { get; } = [];

    public List<(SessionId Session, string? Seat)> Opened { get; } = [];

    public List<SessionId> Looked { get; } = [];

    public List<(SessionId Session, DateTimeOffset EndsAt)> Extended { get; } = [];

    public DriverProblem? RefusingEveryExtension { get; set; }

    public bool ExtensionUnreachable { get; set; }

    public TimeSpan? CutsEveryExtensionTo { get; set; }

    public int HealthAsked { get; private set; }

    public DriverHello Hello { get; set; } = new(DriverProtocol.Version, "stand-in", ["recording", "live", "typedTuning"]);

    public bool Unreachable { get; set; }

    public Exception? UnreachableBecause { get; set; }

    public bool HealthUnreachable { get; set; }

    public DriverProblem? RefusingHealth { get; set; }

    public DriverProblem? RefusingToStart { get; set; }

    public SessionState StateOnStart { get; set; } = SessionState.Active;

    public string? FailureCauseOnStart { get; set; }

    public string? FailureTitleOnStart { get; set; }

    public DriverProblem? RefusingToOpen { get; set; }

    public bool OpeningUnreachable { get; set; }

    public bool StreamRefusesToClose { get; set; }

    public TaskCompletionSource? BeforeOpening { get; set; }

    public Func<SessionId, DriverCall<SessionSnapshot>>? Recalled { get; set; }

    public Exception? ThrowOnStart { get; set; }

    public Action<StartSessionRequest>? WhenStarting { get; set; }

    public List<SessionSnapshot> Active { get; } = [];

    public int ActiveAsked { get; private set; }

    public bool RefusingEveryStop { get; set; }

    public IReadOnlyList<TunerSnapshot>? Tuners { get; set; }

    public int TunersAsked { get; private set; }

    public PipeWriter Writer => pipe.Writer;

    public SessionId? Held
    {
        get
        {
            lock (gate)
            {
                return Started.Count > 0 ? Started[^1].SessionId : null;
            }
        }
    }

    public DateTimeOffset HeldTo(DateTimeOffset asked)
        => CutsEveryExtensionTo is { } window ? DateTimeOffset.UnixEpoch + window : asked;

    public SessionSnapshot Snapshot(SessionState state, SessionStopReason reason, string? failureCause = null)
        => new(Held!.Value, SessionPurpose.Live, DeviceId, state, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(4))
        {
            StopReason = reason,
            Concluded = state is SessionState.Stopped or SessionState.Failed,
            FailureCause = failureCause,
        };

    public Task<DriverCall<DriverHello>> GetHealthAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            HealthAsked++;
        }

        if (RefusingHealth is { } refusal)
        {
            return Task.FromResult(DriverCall<DriverHello>.Refused(refusal));
        }

        return Task.FromResult(Unreachable || HealthUnreachable
            ? DriverCall<DriverHello>.Unreachable("The driver's socket could not be reached.", UnreachableBecause)
            : DriverCall<DriverHello>.Reached(Hello));
    }

    public Task<DriverCall<SessionSnapshot>> StartSessionAsync(StartSessionRequest request, CancellationToken cancellationToken)
    {
        WhenStarting?.Invoke(request);

        if (ThrowOnStart is { } thrown)
        {
            throw thrown;
        }

        if (Unreachable)
        {
            return Task.FromResult(DriverCall<SessionSnapshot>.Unreachable("The driver's socket could not be reached.", UnreachableBecause));
        }

        if (RefusingToStart is { } refusal)
        {
            return Task.FromResult(DriverCall<SessionSnapshot>.Refused(refusal));
        }

        lock (gate)
        {
            Started.Add(request);
        }

        return Task.FromResult(DriverCall<SessionSnapshot>.Reached(
            new SessionSnapshot(request.SessionId, request.Purpose, DeviceId, StateOnStart, DateTimeOffset.UnixEpoch)
            {
                FailureCause = FailureCauseOnStart,
                FailureTitle = FailureTitleOnStart,
            }));
    }

    public async Task<DriverCall<Stream>> OpenSessionStreamAsync(SessionId sessionId, string? subscriber, CancellationToken cancellationToken)
    {
        if (BeforeOpening is { } held)
        {
            await held.Task.WaitAsync(cancellationToken);
        }

        lock (gate)
        {
            Opened.Add((sessionId, subscriber));
        }

        if (OpeningUnreachable)
        {
            return DriverCall<Stream>.Unreachable("The driver's socket could not be reached.", UnreachableBecause);
        }

        if (RefusingToOpen is { } refusal)
        {
            return DriverCall<Stream>.Refused(refusal);
        }

        Stream reading = pipe.Reader.AsStream();

        return DriverCall<Stream>.Reached(StreamRefusesToClose ? new Unclosable(reading) : reading);
    }

    public Task<DriverCall<SessionSnapshot>> ExtendSessionAsync(
        SessionId sessionId,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Extended.Add((sessionId, endsAt));
        }

        if (Unreachable || ExtensionUnreachable)
        {
            return Task.FromResult(DriverCall<SessionSnapshot>.Unreachable("The driver's socket could not be reached.", UnreachableBecause));
        }

        if (RefusingEveryExtension is { } refusal)
        {
            return Task.FromResult(DriverCall<SessionSnapshot>.Refused(refusal));
        }

        return Task.FromResult(DriverCall<SessionSnapshot>.Reached(
            new SessionSnapshot(sessionId, SessionPurpose.Live, DeviceId, SessionState.Active, DateTimeOffset.UnixEpoch, HeldTo(endsAt))
            {
                StopReason = SessionStopReason.Running,
            }));
    }

    public Task<DriverCall<SessionSnapshot>> StopSessionAsync(SessionId sessionId, string reason, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Stopped.Add((sessionId, reason));
        }

        return Task.FromResult(RefusingEveryStop
            ? DriverCall<SessionSnapshot>.Unreachable("The driver's socket could not be reached.", UnreachableBecause)
            : DriverCall<SessionSnapshot>.Reached(null));
    }

    public Task<DriverCall<SessionSnapshot>> GetSessionAsync(SessionId sessionId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Looked.Add(sessionId);
        }

        if (Unreachable)
        {
            return Task.FromResult(DriverCall<SessionSnapshot>.Unreachable("The driver's socket could not be reached.", UnreachableBecause));
        }

        return Task.FromResult(Recalled is { } recalled
            ? recalled(sessionId)
            : DriverCall<SessionSnapshot>.Reached(Snapshot(SessionState.Active, SessionStopReason.Running)));
    }

    public Task<DriverCall<IReadOnlyList<TunerSnapshot>>> GetTunersAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            TunersAsked++;
        }

        return Task.FromResult(Tuners is { } seen
            ? DriverCall<IReadOnlyList<TunerSnapshot>>.Reached(seen)
            : DriverCall<IReadOnlyList<TunerSnapshot>>.Unreachable("The driver's socket could not be reached.", UnreachableBecause));
    }

    public Task<DriverCall<IReadOnlyList<DetectedDeviceDto>>> GetDetectedDevicesAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerLedgerDto>> GetTunerLedgerAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerLedgerDto>> ReplaceTunerLedgerAsync(IReadOnlyList<TunerConfigEntry> tuners, string? expectedSavedHash, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerLedgerDto>> SwitchLnbPowerAsync(
        string deviceId,
        bool on,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<DriverRestartDto>> RequestRestartAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerSnapshot>> ToggleTunerAsync(string deviceId, bool disabled, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<SessionSnapshot>>> GetActiveSessionsAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            ActiveAsked++;

            return Task.FromResult(Unreachable
                ? DriverCall<IReadOnlyList<SessionSnapshot>>.Unreachable("The driver's socket could not be reached.", UnreachableBecause)
                : DriverCall<IReadOnlyList<SessionSnapshot>>.Reached([.. Active]));
        }
    }

    public Task<DriverCall<IReadOnlyList<DiagnosticSnapshot>>> GetDiagnosticsAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<DriverLogsDto>> GetLogsAsync(long after, int limit, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<DriverLogsDto>> GetBootLogsAsync(
        string bootId,
        long after,
        int limit,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<StorageDiskDto>>> GetDisksAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<StorageRootDto>>> GetStorageAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<StrayFileErasedDto>> EraseStrayFileAsync(
        StrayFileErasureRequest request,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<RecordingErasedDto>> EraseRecordingAsync(string recordingId, string outputRoot, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<Stream>> OpenEventsAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    private sealed class Unclosable(Stream inner) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => inner.ReadAsync(buffer, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) => throw new IOException("the stream would not close.");
    }
}

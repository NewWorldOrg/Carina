using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.TestSupport;

public sealed class RecordingDriver : IDriverClient, IRecordingDiskDriver
{
    private static readonly DateTimeOffset Epoch = new(2026, 8, 26, 20, 0, 0, TimeSpan.Zero);

    private readonly Lock gate = new();

    public string DeviceId { get; set; } = "adapter0";

    public long FreeBytes { get; set; } = 4_000_000_000_000L;

    public string RootName { get; set; } = "primary";

    public IReadOnlyList<StorageRootDto>? Roots { get; set; }

    public DriverCall<IReadOnlyList<StorageRootDto>>? StorageSays { get; set; }

    public IReadOnlyList<StorageDiskDto>? Disks { get; set; }

    public DriverCall<IReadOnlyList<StorageDiskDto>>? DisksSay { get; set; }

    public Func<string, DriverCall<StorageDiskDto>>? Prepares { get; set; }

    public List<string> Prepared { get; } = [];

    public DriverCall<SessionSnapshot>? RefusesToStart { get; set; }

    public Dictionary<string, DriverCall<SessionSnapshot>> RefusesToStartOn { get; } = [];

    public DriverCall<SessionSnapshot>? RefusesToStop { get; set; }

    public List<string> Log { get; } = [];

    public List<StartSessionRequest> Started { get; } = [];

    public List<string> StopReasons { get; } = [];

    public List<SessionId> Stopped { get; } = [];

    public Exception? RefusingStorage { get; set; }

    public Exception? ThrowingOnStart { get; set; }

    public Exception? ThrowingOnStop { get; set; }

    public List<CancellationToken> StopTokens { get; } = [];

    public List<SessionId> Asked { get; } = [];

    public List<(SessionId Session, DateTimeOffset EndsAt)> Extended { get; } = [];

    public DriverCall<SessionSnapshot>? RefusesToExtend { get; set; }

    public TimeSpan ExtendsByLessThanAsked { get; set; }

    public DriverCall<SessionSnapshot>? AnswersWhenAsked { get; set; }

    public bool HoldsWhatItStarted { get; set; }

    public Task<DriverCall<DriverLogsDto>> GetLogsAsync(long after, int limit, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<DriverLogsDto>> GetBootLogsAsync(
        string bootId,
        long after,
        int limit,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<StorageDiskDto>>> GetDisksAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Log.Add("disks");
        }

        if (DisksSay is { } said)
        {
            return Task.FromResult(said);
        }

        return Disks is { } disks
            ? Task.FromResult(DriverCall<IReadOnlyList<StorageDiskDto>>.Reached(disks))
            : throw new NotSupportedException();
    }

    public Task<DriverCall<StorageDiskDto>> PrepareDiskAsync(string folder, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Prepared.Add(folder);
        }

        return Prepares is { } prepares
            ? Task.FromResult(prepares(folder))
            : throw new NotSupportedException();
    }

    public Task<DriverCall<IReadOnlyList<StorageRootDto>>> GetStorageAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Log.Add("storage");
        }

        if (RefusingStorage is { } refusal)
        {
            return Task.FromException<DriverCall<IReadOnlyList<StorageRootDto>>>(refusal);
        }

        if (StorageSays is { } said)
        {
            return Task.FromResult(said);
        }

        if (Roots is { } roots)
        {
            return Task.FromResult(DriverCall<IReadOnlyList<StorageRootDto>>.Reached(roots));
        }

        return Task.FromResult(DriverCall<IReadOnlyList<StorageRootDto>>.Reached(
        [
            new StorageRootDto
            {
                Name = RootName,
                FreeBytes = FreeBytes,
                TotalBytes = 8_000_000_000_000L,
                Writable = true,
            },
        ]));
    }

    public Task<DriverCall<SessionSnapshot>> StartSessionAsync(
        StartSessionRequest request,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Log.Add($"start:{request.SessionId}");
            Started.Add(request);
        }

        if (ThrowingOnStart is { } thrown)
        {
            return Task.FromException<DriverCall<SessionSnapshot>>(thrown);
        }

        if (request.OutputRoot is { } root && RefusesToStartOn.TryGetValue(root, out DriverCall<SessionSnapshot>? refusal))
        {
            return Task.FromResult(refusal);
        }

        return Task.FromResult(RefusesToStart ?? DriverCall<SessionSnapshot>.Reached(
            new SessionSnapshot(
                request.SessionId,
                request.Purpose,
                DeviceId,
                SessionState.Active,
                request.EndsAt!.Value.AddMinutes(-1))
            {
                EndsAt = request.EndsAt,
                OutputRoot = request.OutputRoot,
                RecordingId = request.RecordingId,
            }));
    }

    public Task<DriverCall<SessionSnapshot>> ExtendSessionAsync(
        SessionId sessionId,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Log.Add($"extend:{sessionId}");
            Extended.Add((sessionId, endsAt));
        }

        if (RefusesToExtend is { } refusal)
        {
            return Task.FromResult(refusal);
        }

        DateTimeOffset granted = endsAt - ExtendsByLessThanAsked;

        return Task.FromResult(DriverCall<SessionSnapshot>.Reached(
            new SessionSnapshot(
                sessionId,
                SessionPurpose.Recording,
                DeviceId,
                SessionState.Active,
                granted.AddMinutes(-1))
            {
                EndsAt = granted,
                OutputRoot = RootName,
            }));
    }

    public Task<DriverCall<SessionSnapshot>> StopSessionAsync(
        SessionId sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Log.Add($"stop:{sessionId}");
            StopReasons.Add(reason);
            Stopped.Add(sessionId);
            StopTokens.Add(cancellationToken);
        }

        if (ThrowingOnStop is { } thrown)
        {
            return Task.FromException<DriverCall<SessionSnapshot>>(thrown);
        }

        return Task.FromResult(RefusesToStop ?? DriverCall<SessionSnapshot>.Reached(
            new SessionSnapshot(
                sessionId,
                SessionPurpose.Recording,
                DeviceId,
                SessionState.Stopped,
                Epoch)));
    }

    public Task<DriverCall<DriverHello>> GetHealthAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<TunerSnapshot>>> GetTunersAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<DetectedDeviceDto>>> GetDetectedDevicesAsync(
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerLedgerDto>> GetTunerLedgerAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerLedgerDto>> ReplaceTunerLedgerAsync(
        IReadOnlyList<TunerConfigEntry> tuners,
        string? expectedSavedHash,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerLedgerDto>> SwitchLnbPowerAsync(
        string deviceId,
        bool on,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<DriverRestartDto>> RequestRestartAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerSnapshot>> ToggleTunerAsync(
        string deviceId,
        bool disabled,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<SessionSnapshot>>> GetActiveSessionsAsync(
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<SessionSnapshot>> GetSessionAsync(
        SessionId sessionId,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Log.Add($"ask:{sessionId}");
            Asked.Add(sessionId);
        }

        if (AnswersWhenAsked is { } scripted)
        {
            return Task.FromResult(scripted);
        }

        return Task.FromResult(HoldsWhatItStarted
            ? DriverCall<SessionSnapshot>.Reached(
                new SessionSnapshot(
                    sessionId,
                    SessionPurpose.Recording,
                    DeviceId,
                    SessionState.Active,
                    Epoch))
            : DriverCall<SessionSnapshot>.Refused(new DriverProblem("noSuchSession", [])));
    }

    public Task<DriverCall<IReadOnlyList<DiagnosticSnapshot>>> GetDiagnosticsAsync(
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<Stream>> OpenSessionStreamAsync(
        SessionId sessionId,
        string? subscriber,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<StrayFileErasedDto>> EraseStrayFileAsync(
        StrayFileErasureRequest request,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<RecordingErasedDto>> EraseRecordingAsync(
        string recordingId,
        string outputRoot,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<Stream>> OpenEventsAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();
}

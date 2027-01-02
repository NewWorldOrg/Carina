using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.TestSupport;

public sealed class ErasingDriverClient : IDriverClient
{
    public DriverCall<RecordingErasedDto> Answer { get; set; } =
        DriverCall<RecordingErasedDto>.Reached(new RecordingErasedDto { FileRemoved = true });

    public Func<string, string, DriverCall<RecordingErasedDto>>? StandingInForTheDriver { get; set; }

    public List<(string RecordingId, string OutputRoot)> Asked { get; } = [];

    public DriverCall<IReadOnlyList<StorageRootDto>> Declaring { get; set; } =
        DriverCall<IReadOnlyList<StorageRootDto>>.Reached(
        [
            new StorageRootDto { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true },
            new StorageRootDto { Name = "bulk", FreeBytes = 10, TotalBytes = 20, Writable = true },
        ]);

    public DriverCall<StrayFileErasedDto> StrayAnswer { get; set; } =
        DriverCall<StrayFileErasedDto>.Reached(new StrayFileErasedDto { FileRemoved = true });

    public Func<StrayFileErasureRequest, DriverCall<StrayFileErasedDto>>? StandingInForTheDriverOnStrays { get; set; }

    public List<StrayFileErasureRequest> AskedAboutStrays { get; } = [];

    public Task<DriverCall<RecordingErasedDto>> EraseRecordingAsync(
        string recordingId,
        string outputRoot,
        CancellationToken cancellationToken)
    {
        Asked.Add((recordingId, outputRoot));

        return Task.FromResult(StandingInForTheDriver?.Invoke(recordingId, outputRoot) ?? Answer);
    }

    public Task<DriverCall<StrayFileErasedDto>> EraseStrayFileAsync(
        StrayFileErasureRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        AskedAboutStrays.Add(request);

        return Task.FromResult(StandingInForTheDriverOnStrays?.Invoke(request) ?? StrayAnswer);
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
        => throw new NotSupportedException();

    public Task<DriverCall<SessionSnapshot>> StartSessionAsync(
        StartSessionRequest request,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<SessionSnapshot>> ExtendSessionAsync(
        SessionId sessionId,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<SessionSnapshot>> StopSessionAsync(
        SessionId sessionId,
        string reason,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<IReadOnlyList<DiagnosticSnapshot>>> GetDiagnosticsAsync(
        CancellationToken cancellationToken)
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
        => Task.FromResult(Declaring);

    public Task<DriverCall<Stream>> OpenSessionStreamAsync(
        SessionId sessionId,
        string? subscriber,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<Stream>> OpenEventsAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();
}

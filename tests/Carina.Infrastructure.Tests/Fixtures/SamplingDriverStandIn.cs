using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Fixtures.Quality;

internal sealed class SamplingDriverStandIn : IDriverClient
{
    public DriverCall<DriverHello> Greeting { get; set; } =
        DriverCall<DriverHello>.Reached(new DriverHello(DriverProtocol.Version, "instance-a", []));

    public DriverCall<IReadOnlyList<TunerSnapshot>> Tuners { get; set; } =
        DriverCall<IReadOnlyList<TunerSnapshot>>.Reached([]);

    public Task<DriverCall<DriverHello>> GetHealthAsync(CancellationToken cancellationToken)
        => Task.FromResult(Greeting);

    public Task<DriverCall<IReadOnlyList<TunerSnapshot>>> GetTunersAsync(CancellationToken cancellationToken)
        => Task.FromResult(Tuners);

    public Task<DriverCall<IReadOnlyList<DetectedDeviceDto>>> GetDetectedDevicesAsync(CancellationToken cancellationToken)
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

    public DriverCall<IReadOnlyList<SessionSnapshot>> Sessions { get; set; } =
        DriverCall<IReadOnlyList<SessionSnapshot>>.Reached([]);

    public Task<DriverCall<IReadOnlyList<SessionSnapshot>>> GetActiveSessionsAsync(CancellationToken cancellationToken)
        => Task.FromResult(Sessions);

    public Task<DriverCall<SessionSnapshot>> GetSessionAsync(SessionId sessionId, CancellationToken cancellationToken)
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

    public Task<DriverCall<RecordingErasedDto>> EraseRecordingAsync(
        string recordingId,
        string outputRoot,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<Stream>> OpenSessionStreamAsync(
        SessionId sessionId,
        string? subscriber,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<Stream>> OpenEventsAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();
}

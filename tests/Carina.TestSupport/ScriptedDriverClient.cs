using Carina.Domain.Channels;
using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.TestSupport;

public sealed record ChannelScript
{
    public byte[]? Bytes { get; init; }

    public Func<PacedStream>? Paced { get; init; }

    public SignalLock Lock { get; init; } = SignalLock.Locked;

    public bool Measured { get; init; } = true;

    public int? CnrMilliDecibels { get; init; } = 21_500;

    public SessionState State { get; init; } = SessionState.Active;

    public string? FailureCause { get; init; }

    public string? FailureTitle { get; init; }

    public DriverProblem? Refusal { get; init; }

    public DriverProblem? StreamRefusal { get; init; }

    public static ChannelScript Carrying(byte[] bytes) => new() { Bytes = bytes };

    public static ChannelScript NoLock() =>
        new() { Lock = SignalLock.NotLocked, Bytes = [] };

    public static ChannelScript Silent() => new() { Bytes = [] };
}

public sealed class ScriptedDriverClient : IDriverClient
{
    private readonly Dictionary<TuningParameters, ChannelScript> scripts = [];
    private readonly Dictionary<SessionId, TuningParameters> live = [];
    private readonly HashSet<SessionId> sampled = [];
    private readonly Lock gate = new();

    public string DeviceId { get; init; } = "adapter0";

    public string InstanceId { get; set; } = "instance-a";

    public int BusyRefusalsRemaining { get; set; }

    public string? UnreachableFrom { get; set; }

    public Exception? UnreachableCause { get; set; }

    public string? TunersFailure { get; set; }

    public string? GreetingFailure { get; set; }

    public List<TuningParameters> Started { get; } = [];

    public Action<TuningParameters>? Starting { get; set; }

    public List<SessionPurpose> Purposes { get; } = [];

    public List<SessionId> Stopped { get; } = [];

    public List<int> StopsBeforeEachStart { get; } = [];

    public List<SessionId?> Replacing { get; } = [];

    public IReadOnlyList<string> Capabilities { get; set; } = [DriverCapabilities.TypedTuning];

    public TaskCompletionSource? StopHeld { get; set; }

    public DriverCall<SessionSnapshot>? StopAnswer { get; set; }

    public IReadOnlyList<SessionId> Live
    {
        get
        {
            lock (gate)
            {
                return [.. live.Keys];
            }
        }
    }

    public ScriptedDriverClient Hold(SessionId sessionId, TuningParameters tuning)
    {
        lock (gate)
        {
            live[sessionId] = tuning;
        }

        return this;
    }

    public ScriptedDriverClient Script(TuningParameters tuning, ChannelScript script)
    {
        scripts[tuning] = script;

        return this;
    }

    public Task<DriverCall<DriverHello>> GetHealthAsync(CancellationToken cancellationToken)
        => Task.FromResult(GreetingFailure is { } failure
            ? DriverCall<DriverHello>.Unreachable(failure, UnreachableCause)
            : DriverCall<DriverHello>.Reached(
                new DriverHello(DriverProtocol.Version, InstanceId, Capabilities)));

    public int TunerReads { get; private set; }

    public Task<DriverCall<IReadOnlyList<TunerSnapshot>>> GetTunersAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            TunerReads++;

            if (TunersFailure is { } failure)
            {
                return Task.FromResult(DriverCall<IReadOnlyList<TunerSnapshot>>.Unreachable(failure, UnreachableCause));
            }

            TunerSnapshot[] snapshots = live
                .Select(entry => new TunerSnapshot(DeviceId, TunerKind.Terrestrial, TunerState.Busy)
                {
                    CurrentSession = new CurrentSessionDto
                    {
                        SessionId = entry.Key,
                        Purpose = SessionPurpose.Scan,
                    },
                    SignalQuality = sampled.Contains(entry.Key)
                        ? QualityOf(Script(entry.Value))
                        : null,
                })
                .ToArray();

            return Task.FromResult(
                DriverCall<IReadOnlyList<TunerSnapshot>>.Reached(
                    snapshots.Length > 0
                        ? snapshots
                        : [new TunerSnapshot(DeviceId, TunerKind.Terrestrial, TunerState.Idle)]));
        }
    }

    public Task<DriverCall<SessionSnapshot>> StartSessionAsync(
        StartSessionRequest request,
        CancellationToken cancellationToken)
    {
        TuningParameters tuning = TuningOf(request.Tune!);

        Starting?.Invoke(tuning);

        lock (gate)
        {
            Started.Add(tuning);
            StopsBeforeEachStart.Add(Stopped.Count);
            Replacing.Add(request.ReplacesSessionId);
            Purposes.Add(request.Purpose);

            if (UnreachableFrom is { } failure && Started.Count > 1)
            {
                return Task.FromResult(DriverCall<SessionSnapshot>.Unreachable(failure, UnreachableCause));
            }

            if (BusyRefusalsRemaining > 0)
            {
                BusyRefusalsRemaining--;
                Started.RemoveAt(Started.Count - 1);
                StopsBeforeEachStart.RemoveAt(StopsBeforeEachStart.Count - 1);
                Replacing.RemoveAt(Replacing.Count - 1);

                return Task.FromResult(DriverCall<SessionSnapshot>.Refused(
                    new DriverProblem(SessionRefusalTitles.NoDeviceFree, ["Every usable tuner is busy."])));
            }

            ChannelScript script = Script(tuning);

            if (script.Refusal is { } refusal)
            {
                return Task.FromResult(DriverCall<SessionSnapshot>.Refused(refusal));
            }

            live[request.SessionId] = tuning;

            return Task.FromResult(DriverCall<SessionSnapshot>.Reached(
                new SessionSnapshot(
                    request.SessionId,
                    SessionPurpose.Scan,
                    DeviceId,
                    script.State,
                    DateTimeOffset.UnixEpoch)
                {
                    InstanceId = InstanceId,
                    FailureCause = script.FailureCause,
                    FailureTitle = script.FailureTitle,
                }));
        }
    }

    public Task<DriverCall<Stream>> OpenSessionStreamAsync(
        SessionId sessionId,
        string? subscriber,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!live.TryGetValue(sessionId, out TuningParameters? tuning))
            {
                return Task.FromResult(DriverCall<Stream>.Unreachable("That session is not open."));
            }

            ChannelScript script = Script(tuning);

            if (script.StreamRefusal is { } refusal)
            {
                return Task.FromResult(DriverCall<Stream>.Refused(refusal));
            }

            sampled.Add(sessionId);
            RiddenAs.Add(subscriber ?? string.Empty);

            Stream stream = script.Paced is { } paced
                ? paced()
                : PacedStream.Ungated(script.Bytes ?? []);

            return Task.FromResult(DriverCall<Stream>.Reached(stream));
        }
    }

    public Task<DriverCall<SessionSnapshot>> ExtendSessionAsync(
        SessionId sessionId,
        DateTimeOffset endsAt,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<SessionSnapshot>> StopSessionAsync(
        SessionId sessionId,
        string reason,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Stopped.Add(sessionId);
            live.Remove(sessionId);
            sampled.Remove(sessionId);
        }

        return StopHeld is { } held
            ? AnsweredOnceLetGoAsync(held)
            : Task.FromResult(StopAnswer ?? DriverCall<SessionSnapshot>.Reached(null));
    }

    private static async Task<DriverCall<SessionSnapshot>> AnsweredOnceLetGoAsync(TaskCompletionSource held)
    {
        await held.Task;

        return DriverCall<SessionSnapshot>.Reached(null);
    }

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

    public Task<DriverCall<DriverRestartDto>> RequestRestartAsync(
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public Task<DriverCall<TunerSnapshot>> ToggleTunerAsync(
        string deviceId,
        bool disabled,
        CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public List<SessionSnapshot> Open { get; } = [];

    public List<string> RiddenAs { get; } = [];

    public DriverCall<IReadOnlyList<SessionSnapshot>>? ActiveSessionsAnswer { get; set; }

    public Task<DriverCall<IReadOnlyList<SessionSnapshot>>> GetActiveSessionsAsync(
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(
                ActiveSessionsAnswer ?? DriverCall<IReadOnlyList<SessionSnapshot>>.Reached([.. Open]));
        }
    }

    public Task<DriverCall<SessionSnapshot>> GetSessionAsync(
        SessionId sessionId,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(live.ContainsKey(sessionId)
                ? DriverCall<SessionSnapshot>.Reached(
                    new SessionSnapshot(sessionId, SessionPurpose.Live, DeviceId, SessionState.Active, DateTimeOffset.UnixEpoch)
                    {
                        InstanceId = InstanceId,
                    })
                : DriverCall<SessionSnapshot>.Refused(DriverProblem.ForStatus(404)));
        }
    }

    public Task<DriverCall<IReadOnlyList<DiagnosticSnapshot>>> GetDiagnosticsAsync(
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

    public DriverCall<IReadOnlyList<StorageRootDto>>? StorageAnswer { get; set; }

    public int StorageReads { get; private set; }

    public TaskCompletionSource? StorageHold { get; set; }

    public TaskCompletionSource StorageEntered { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Func<long, int, DriverCall<DriverLogsDto>> LogsAnswer { get; set; }
        = (_, _) => DriverCall<DriverLogsDto>.Unreachable("No log lines were scripted.");

    public List<(long After, int Limit)> LogAsks { get; } = [];

    public Task<DriverCall<DriverLogsDto>> GetLogsAsync(long after, int limit, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            LogAsks.Add((after, limit));

            return Task.FromResult(LogsAnswer(after, limit));
        }
    }

    public Func<string, long, int, DriverCall<DriverLogsDto>> BootLogsAnswer { get; set; }
        = (_, _, _) => DriverCall<DriverLogsDto>.Unreachable("No log lines of a boot were scripted.");

    public List<(string BootId, long After, int Limit)> BootLogAsks { get; } = [];

    public Task<DriverCall<DriverLogsDto>> GetBootLogsAsync(
        string bootId,
        long after,
        int limit,
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            BootLogAsks.Add((bootId, after, limit));

            return Task.FromResult(BootLogsAnswer(bootId, after, limit));
        }
    }

    public Task<DriverCall<IReadOnlyList<StorageDiskDto>>> GetDisksAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public async Task<DriverCall<IReadOnlyList<StorageRootDto>>> GetStorageAsync(
        CancellationToken cancellationToken)
    {
        lock (gate)
        {
            StorageReads++;
        }

        StorageEntered.TrySetResult();

        if (StorageHold is { } hold)
        {
            await hold.Task;
        }

        lock (gate)
        {
            return StorageAnswer
                ?? DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("No storage was scripted.");
        }
    }

    private ChannelScript Script(TuningParameters tuning)
        => scripts.TryGetValue(tuning, out ChannelScript? script) ? script : ChannelScript.NoLock();

    private static SignalQualityDto? QualityOf(ChannelScript script)
        => script.Measured
            ? new SignalQualityDto
            {
                Lock = script.Lock,
                CnrMilliDecibels = script.CnrMilliDecibels,
                MeasuredAt = DateTimeOffset.UnixEpoch,
            }
            : null;

    private static TuningParameters TuningOf(TuneParams tune)
        => tune.System switch
        {
            TuneSystem.IsdbT => TuningParameters.Terrestrial(tune.IsdbT!.PhysicalChannel),
            TuneSystem.IsdbSBs => TuningParameters.Bs(
                tune.IsdbSBs!.BsChannel,
                new TransportStreamId(tune.IsdbSBs.Tsid)),
            _ => TuningParameters.Cs110(tune.IsdbSCs110!.CsChannel),
        };
}

using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Domain.Quality;
using Carina.Infrastructure.Quality;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Fixtures.Quality;

internal sealed class WatchedSupply : IQualitySupplyReader
{
    public List<SupplyReading> Readings { get; } = [];

    public Task<IReadOnlyList<SupplyReading>> ReadAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<SupplyReading>>([.. Readings]);
}

internal sealed class SupplyWatchHarness
{
    public const string Device = "adapter3.frontend0";

    public static readonly DateTime Noon = new(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc);

    public static readonly CollectionSettings Collection = new();

    public HandTurnedClock Clock { get; } = new(Noon);

    public HeldQualityThresholds Thresholds { get; } = new();

    public HeldQualityIncidents Incidents { get; } = new();

    public WatchedSupply Supply { get; } = new();

    public HeldQualitySignalSamples Samples { get; } = new();

    public HeldQualityLedger Ledger { get; } = new();

    public HeldQualitySignals Signals { get; } = new();

    public SamplingDriverStandIn Driver { get; } = new();

    public SupplyStandingBoard Board { get; } = new();

    public SilentEvents Events { get; } = new();

    public WrittenLines Log { get; } = new();

    public TroublesAlreadyTold Told { get; } = new();

    public SupplyWatchRound Round() => Round(Signals);

    public SupplyWatchRound RoundOverTheSamples()
        => Round(new QualitySignalReader(new HeldQualitySignalRollups(), Samples));

    private SupplyWatchRound Round(IQualitySignalReader signals)
        => new(
            Thresholds,
            Incidents,
            Supply,
            new SupplyWatchDomainService(Samples),
            Ledger,
            signals,
            Driver,
            Board,
            Events,
            Clock,
            Told,
            Log.For<SupplyWatchRound>());

    public void HoldingATuner(DateTimeOffset openedAt)
        => Driver.Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Reached(
        [
            new TunerSnapshot(Device, TunerKind.Terrestrial, TunerState.Busy)
            {
                CurrentSession = new CurrentSessionDto
                {
                    SessionId = SessionId.Parse("live-1"),
                    Purpose = SessionPurpose.Live,
                    StartedAt = openedAt,
                },
            },
        ]);

    public void Answering(params TunerSnapshot[] tuners)
        => Driver.Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Reached(tuners);

    public static TunerSnapshot NotLocking(string deviceId)
        => new(deviceId, TunerKind.Satellite, TunerState.Faulted, Detail: "the device failed to receive")
        {
            Health = new TunerHealthDto
            {
                Level = TunerHealthLevel.Faulted,
                Detail = "the device failed to receive",
                FaultTitle = SessionRefusalTitles.NoLock,
            },
        };

    public static TunerSnapshot FailingToTune(string deviceId)
        => new(deviceId, TunerKind.Satellite, TunerState.Idle)
        {
            Health = new TunerHealthDto
            {
                Level = TunerHealthLevel.Degraded,
                DegradedKind = TunerDegradedKind.TuneFailing,
            },
        };

    public static TunerSnapshot TurnedOff(string deviceId)
        => NotLocking(deviceId) with { State = TunerState.Disabled };

    public static TunerSnapshot Idle(string deviceId)
        => new(deviceId, TunerKind.Satellite, TunerState.Idle)
        {
            Health = new TunerHealthDto { Level = TunerHealthLevel.Healthy },
        };

    public void HoldingNothing()
        => Driver.Tuners = DriverCall<IReadOnlyList<TunerSnapshot>>.Reached(
            [new TunerSnapshot(Device, TunerKind.Terrestrial, TunerState.Idle)]);

    public void Writing(DateTime startedAt, TimeSpan written, DateTime? measuredAt)
    {
        QualitySubject subject = QualitySubject.Of(QualitySubjectKind.Recording, Guid.NewGuid().ToString("N"));

        Supply.Readings.Add(SupplyReading.Of(SupplySilence.RecordingProgress, subject, startedAt + written));
        Supply.Readings.Add(SupplyReading.Of(
            SupplySilence.RecordingMeasurement,
            subject,
            measuredAt ?? startedAt));
    }

    public void Visited(DateTime at)
        => Supply.Readings.Add(SupplyReading.Of(
            SupplySilence.GuideVisits,
            QualitySubject.TheGuideLedger,
            at + Collection.BetweenVisits,
            Collection.LongestBetweenAttempts()));
}

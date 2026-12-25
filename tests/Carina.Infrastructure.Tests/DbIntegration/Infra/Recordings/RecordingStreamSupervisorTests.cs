using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingStreamFixture;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Recordings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RecordingStreamSupervisorTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Ended = Airs.AddMinutes(31);

    private readonly List<ServiceProvider> containers = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ServiceProvider container in containers)
        {
            await container.DisposeAsync();
        }
    }

    [Fact]
    public async Task TheReasonsTheJudgementNamedComeBackOutOfTheLedgerAndReachTheReservation()
    {
        Reservation reservation = Plan(6201);
        await Add(reservation);
        await Claim(reservation.Id);

        Recording recording = Begin(6201, reservation.Id);
        recording.Wrote(TimeSpan.FromSeconds(1750));
        await Add(recording);

        var driver = new WatchedDriver();
        driver.Holding[RecordingSessions.Named(recording.Id)] = Over(recording, SessionStopReason.DeviceFailed);

        RecordingWatch watch = await Supervisor(
                driver,
                new WeighedFiles { Weighs = 3_300_000_000 },
                new WatchClock(Ended),
                recording.Id,
                null)
            .WatchAsync(Cancel);

        await using CarinaDbContext reader = database.Open();
        Recording read = await reader.Set<Recording>().SingleAsync(row => row.Id == recording.Id);

        Assert.Equal(1, watch.Settled);
        Assert.Equal(RecordingOutcome.Truncated, read.Outcome);
        Assert.Equal(
            [RecordingFault.StoppedUnasked, RecordingFault.ShortOfTheWindow],
            read.OutcomeDetail.Select(detail => detail.Fault).ToArray());
        Assert.All(read.OutcomeDetail, detail => Assert.Equal(Ended, detail.NoticedAt));
        Assert.All(read.OutcomeDetail, detail => Assert.Equal(DateTimeKind.Utc, detail.NoticedAt.Kind));
        Assert.All(read.OutcomeDetail, detail => Assert.Equal(string.Empty, detail.Note));
        Assert.Equal(3_300_000_000, read.FileSizeObserved);
        Assert.Equal(Ended, read.StoppedAtActual);
        Assert.Equal("Truncated", await Projected(reservation.Id));
    }

    [Fact(DisplayName = "BR-KD-029: a recording stopped by hand with nothing missing before the stop is kept truncated with only the reason it was given")]
    public async Task ARecordingStoppedByHandWithNothingMissingIsKeptTruncatedWithOnlyItsReason()
    {
        Reservation reservation = Plan(6204);
        await Add(reservation);
        await Claim(reservation.Id);

        Recording recording = Begin(6204, reservation.Id);
        recording.Wrote(TimeSpan.FromSeconds(610));
        recording.Measure(DropCounters.Counted(0, 900), DropTimeline.Unlocated, null, 0, Airs.AddMinutes(10), Airs);
        recording.Note(new OutcomeDetail(RecordingFault.StoppedByHand, null, "the wrong programme", Airs.AddMinutes(10)));
        recording.Abort(Airs.AddMinutes(10));
        await Add(recording);

        var driver = new WatchedDriver();
        driver.Holding[RecordingSessions.Named(recording.Id)] = Over(recording, SessionStopReason.Requested);

        RecordingWatch watch = await Supervisor(
                driver,
                new WeighedFiles { Weighs = 1_150_000_000 },
                new WatchClock(Airs.AddMinutes(11)),
                recording.Id,
                null)
            .WatchAsync(Cancel);

        await using CarinaDbContext reader = database.Open();
        Recording read = await reader.Set<Recording>().SingleAsync(row => row.Id == recording.Id);
        OutcomeDetail kept = Assert.Single(read.OutcomeDetail);

        Assert.Equal(1, watch.Settled);
        Assert.Equal(RecordingOutcome.Truncated, read.Outcome);
        Assert.Equal(RecordingFault.StoppedByHand, kept.Fault);
        Assert.Equal("the wrong programme", kept.Note);
        Assert.Equal("Truncated", await Projected(reservation.Id));
    }

    [Fact]
    public async Task TheEndTheDriverWasToldAboutReachesTheRowAndLetsItStandComplete()
    {
        Reservation reservation = Plan(6203);
        await Add(reservation);
        await Claim(reservation.Id);

        Recording recording = Begin(6203, reservation.Id);
        recording.Wrote(TimeSpan.FromSeconds(1791));
        recording.Measure(DropCounters.Unmeasured, DropTimeline.Unlocated, null, 0, Airs.AddSeconds(1791), Airs);
        await Add(recording);

        var driver = new WatchedDriver();
        driver.Holding[RecordingSessions.Named(recording.Id)] = Over(
            recording,
            SessionStopReason.EndTimeReached,
            endsAt: Airs.AddMinutes(30));

        RecordingWatch watch = await Supervisor(
                driver,
                new WeighedFiles { Weighs = 3_400_000_000 },
                new WatchClock(Ended),
                recording.Id,
                null)
            .WatchAsync(Cancel);

        await using CarinaDbContext reader = database.Open();
        Recording read = await reader.Set<Recording>().SingleAsync(row => row.Id == recording.Id);
        DateTime abortedAt = Assert.NotNull(read.AbortedAt);

        Assert.Equal(1, watch.Settled);
        Assert.Equal(RecordingOutcome.Complete, read.Outcome);
        Assert.Equal(Airs.AddMinutes(30), abortedAt);
        Assert.Equal(TimeSpan.FromMinutes(30), read.Written);
        Assert.Equal(DateTimeKind.Utc, abortedAt.Kind);
        Assert.Empty(read.OutcomeDetail);
        Assert.Equal(Ended, read.StoppedAtActual);
        Assert.Equal("Complete", await Projected(reservation.Id));
    }

    [Fact]
    public async Task ACountThatLandedOnARowSomethingElseMovedIsWrittenOnTopOfWhatLanded()
    {
        Recording recording = Begin(6202, null);
        await Add(recording);

        var driver = new WatchedDriver();
        driver.Holding[RecordingSessions.Named(recording.Id)] = Live(
            recording,
            Airs,
            new SessionCounters(Packets: 1000, Drops: 3, CcMeasured: true));

        RecordingWatch watch = await Supervisor(
                driver,
                new WeighedFiles { Weighs = 0 },
                new WatchClock(Airs.AddMinutes(10)),
                recording.Id,
                () => ExtendAsync(recording.Id, Airs.AddHours(2)))
            .WatchAsync(Cancel);

        await using CarinaDbContext reader = database.Open();
        Recording read = await reader.Set<Recording>().SingleAsync(row => row.Id == recording.Id);

        Assert.Equal(1, watch.Collisions);
        Assert.Equal(DropCounters.Counted(3, 1003), read.Counters);
        Assert.Equal(TimeSpan.FromMinutes(10), read.Written);
        Assert.Equal(Airs.AddHours(2), read.ExpectedWindowEnd);
        Assert.Equal(Airs.AddMinutes(10), read.MeasuredUpdatedAt);
    }

    [Fact(DisplayName = "a stream opened again is added to the one before it in the ledger, and reading it again off the ledger adds it once")]
    public async Task AStreamOpenedAgainIsAddedToTheOneBeforeItInTheLedger()
    {
        Recording recording = Begin(6203, null);
        await Add(recording);

        WatchedDriver driver = new();
        SessionId named = RecordingSessions.Named(recording.Id);
        WatchClock clock = new(Airs.AddMinutes(10));
        RecordingStreamSupervisor supervisor = Supervisor(driver, new WeighedFiles { Weighs = 0 }, clock, recording.Id, null);
        DateTime opened = Airs.AddTicks(1_234_567);
        DateTime reopened = Airs.AddMinutes(11).AddTicks(7_654_321);

        driver.Holding[named] = Live(
            recording,
            opened,
            new SessionCounters(Packets: 1000, Drops: 3, ScrambledPackets: 20, DeviceOverflows: 1, CcMeasured: true, ScrambleMeasured: true));
        await supervisor.WatchAsync(Cancel);

        driver.Holding[named] = Live(
            recording,
            reopened,
            new SessionCounters(Packets: 500, Drops: 2, ScrambledPackets: 5, DeviceOverflows: 2, CcMeasured: true, ScrambleMeasured: true));
        clock.Now = Airs.AddMinutes(12);
        await supervisor.WatchAsync(Cancel);

        driver.Holding[named] = Live(
            recording,
            reopened,
            new SessionCounters(Packets: 800, Drops: 4, ScrambledPackets: 6, DeviceOverflows: 2, CcMeasured: true, ScrambleMeasured: true));
        clock.Now = Airs.AddMinutes(13);
        await supervisor.WatchAsync(Cancel);

        await using CarinaDbContext reader = database.Open();
        Recording read = await reader.Set<Recording>().SingleAsync(row => row.Id == recording.Id);

        Assert.Equal(DropCounters.Counted(7, 1_807), read.Counters);
        Assert.Equal(26, read.ScrambledPackets);
        Assert.Equal(3, read.EovfCount);
        Assert.Equal(DropCounters.Counted(3, 1_003), read.Carried.Counters);
        Assert.Equal(20, read.Carried.ScrambledPackets);
        Assert.Equal(1, read.Carried.Overflows);
    }

    private sealed class OnceOnly
    {
        private int done;

        public bool First() => Interlocked.Exchange(ref done, 1) is 0;
    }

    private sealed class OneRecordingLedger(
        IRecordingRepository inner,
        RecordingId watched,
        OnceOnly once,
        Func<Task>? collide) : IRecordingRepository
    {
        public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken)
            => inner.FindAsync(id, cancellationToken);

        public async Task<IReadOnlyList<Recording>> ListInFlightAsync(CancellationToken cancellationToken)
            => [.. (await inner.ListInFlightAsync(cancellationToken)).Where(row => watched.Equals(row.Id))];

        public Task<IReadOnlyList<Recording>> ListForReservationAsync(
            ReservationId reservationId,
            CancellationToken cancellationToken)
            => inner.ListForReservationAsync(reservationId, cancellationToken);

        public Task AddAsync(Recording recording, CancellationToken cancellationToken)
            => inner.AddAsync(recording, cancellationToken);

        public async Task SaveAsync(Recording recording, CancellationToken cancellationToken)
        {
            if (collide is not null && watched.Equals(recording.Id) && once.First())
            {
                await collide();
            }

            await inner.SaveAsync(recording, cancellationToken);
        }
    }

    private async Task ExtendAsync(RecordingId id, DateTime until)
    {
        await using CarinaDbContext other = database.Open();
        Recording theirs = await other.Set<Recording>().SingleAsync(row => row.Id == id);
        theirs.Extend(until);
        await other.SaveChangesAsync();
    }

    private RecordingStreamSupervisor Supervisor(
        WatchedDriver driver,
        WeighedFiles files,
        TimeProvider clock,
        RecordingId watched,
        Func<Task>? collide)
    {
        var once = new OnceOnly();
        ServiceProvider container = database.Infrastructure(replace =>
        {
            replace.AddSingleton<IDriverClient>(driver);
            replace.AddSingleton<IDriverStatusReader>(new HeldStatus(Connected()));
            replace.AddSingleton<IRecordingFileWeigher>(files);
            replace.AddSingleton(Settings);
            replace.AddSingleton(clock);
            replace.AddSingleton<IServiceTuningDirectory>(new ResolvedTuning(Terrestrial));
            RegisteredServices.Wrap<IRecordingRepository>(
                replace,
                inner => new OneRecordingLedger(inner, watched, once, collide));
        });
        containers.Add(container);

        return container.GetRequiredService<RecordingStreamSupervisor>();
    }

    private static Reservation Plan(int eventId)
        => Reservation.Plan(
            ReservationId.New(),
            Programme(eventId),
            null,
            Priority.Default,
            Airs,
            Airs.AddMinutes(30),
            true,
            Margin.None,
            Margin.None,
            Snapshot(),
            null,
            BroadcastGroupRole.Standalone,
            Airs);

    private static Recording Begin(int eventId, ReservationId? reservationId)
    {
        RecordingId id = RecordingId.New();

        return Recording.Begin(
            id,
            reservationId,
            Programme(eventId),
            new OutputRoot("primary"),
            RecordingFileName.For(id, ".ts"),
            Airs,
            Airs.AddMinutes(30),
            Snapshot(),
            null,
            BroadcastGroupRole.Standalone,
            Airs,
            new TunerDeviceId("adapter1"));
    }

    private static ProgrammeRef Programme(int eventId)
        => new(new NetworkId(32736), new ServiceId(1024), new EventId(eventId), Airs);

    private static ProgrammeSnapshot Snapshot()
        => new(
            "A programme",
            "What it is about",
            string.Empty,
            [new ProgrammeGenre(7, 1)],
            Airs,
            AudioMode.Undetermined,
            ProgrammeSnapshot.SoundsUnannounced);

    private async Task Add<T>(T entity)
        where T : class
    {
        await using CarinaDbContext context = database.Open();
        context.Add(entity);
        await context.SaveChangesAsync();
    }

    private async Task Claim(ReservationId id)
        => await RunAsync(
            $"UPDATE reservation SET started_at = timestamptz '2026-08-26 20:00:00+00' WHERE id = '{id.Value}'");

    private async Task<string?> Projected(ReservationId id)
    {
        await using CarinaDbContext context = database.Open();
        await using var connection = new NpgsqlConnection(context.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var reading = new NpgsqlCommand(
            $"SELECT recording_outcome FROM reservation WHERE id = '{id.Value}'",
            connection);
        object? read = await reading.ExecuteScalarAsync();

        return read is DBNull ? null : read as string;
    }

    private async Task RunAsync(string sql)
    {
        await using CarinaDbContext context = database.Open();
        await using var connection = new NpgsqlConnection(context.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var running = new NpgsqlCommand(sql, connection);
        await running.ExecuteNonQueryAsync();
    }
}

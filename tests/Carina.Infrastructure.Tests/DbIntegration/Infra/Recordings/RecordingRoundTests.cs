using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class RecordingRoundTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>
{
    private static readonly DateTime Airs = new(2026, 8, 26, 20, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Made = new(2026, 8, 26, 12, 0, 0, DateTimeKind.Utc);

    private static readonly RecordingSettings Settings = new(
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        new OutputRoot("primary"),
        RecordingSettings.HoldingAnUnannouncedEnd);

    [Fact]
    public async Task TwoRecordersReachingForTheSameReservationStartOneRecording()
    {
        await Clear();
        ReservationId airing = await Plan(51001, ReservationState.Scheduled);
        var driver = new RecordingDriver();

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope one = container.CreateAsyncScope();
        await using AsyncServiceScope other = container.CreateAsyncScope();

        RecordingRun[] runs = await Task.WhenAll(
            Round(one).RunAsync(CancellationToken.None),
            Round(other).RunAsync(CancellationToken.None));

        Assert.Equal(1, runs.Sum(run => run.Started.Count));
        Assert.Single(driver.Started);
        Assert.Equal(1L, await Count("SELECT count(*) FROM recording"));
        Assert.Equal(Airs, await Read(airing, "started_at"));
        Assert.Equal(1, runs.Count(run => run.Started.Count is 1));
        Assert.Equal(1, runs.Count(run => run.Started.Count is 0));
        Assert.Empty(runs.SelectMany(run => run.Unconfirmed));
        Assert.DoesNotContain(
            runs.SelectMany(run => run.Refused),
            refusal => refusal.Kind is not RecordingRefusalKind.ClaimLostToAnother);
    }

    [Fact]
    public async Task ARecorderThatLostTheClaimBetweenReadingAndTakingStartsNothing()
    {
        await Clear();
        ReservationId airing = await Plan(51501, ReservationState.Scheduled);
        var driver = new RecordingDriver();

        await using ServiceProvider elsewhere = database.Infrastructure();
        await using ServiceProvider container = Container(
            driver,
            services => RegisteredServices.Wrap<IReservationRecordingContract>(
                services,
                inner => new ClaimedByAnother(inner, () => ClaimElsewhereAsync(elsewhere, airing))));
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RecordingRun run = await Round(scope).RunAsync(CancellationToken.None);

        Assert.Empty(run.Started);
        Assert.Empty(driver.Started);
        Assert.Equal(0L, await Count("SELECT count(*) FROM recording"));
        Assert.Equal(RecordingRefusalKind.ClaimLostToAnother, Assert.Single(run.Refused).Kind);
        Assert.Equal(Airs, await Read(airing, "started_at"));
    }

    [Fact]
    public async Task AReservationInConflictIsNotStartedWhenTheTickReachesIt()
    {
        await Clear();
        ReservationId contested = await Plan(51101, ReservationState.Conflict);
        var driver = new RecordingDriver();

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        RecordingRun run = await Round(scope).RunAsync(CancellationToken.None);

        Assert.Empty(run.Started);
        Assert.Empty(driver.Started);
        Assert.Equal(0L, await Count("SELECT count(*) FROM recording"));
        Assert.Null(await Read(contested, "started_at"));
        Assert.Equal("Conflict", await Read(contested, "composite_state"));
    }

    [Fact]
    public async Task TheRowTheTickWritesIsOneTheDatabaseTakes()
    {
        await Clear();
        ReservationId airing = await Plan(51201, ReservationState.Scheduled);
        var driver = new RecordingDriver();

        await using ServiceProvider container = Container(driver);

        await using (AsyncServiceScope scope = container.CreateAsyncScope())
        {
            await Round(scope).RunAsync(CancellationToken.None);
        }

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        Recording written = await Store(reading).Set<Recording>().SingleAsync();

        Assert.Equal(airing, written.ReservationId);
        Assert.Equal(new DateTime(2026, 8, 26, 20, 0, 15, DateTimeKind.Utc), written.ExpectedWindowStart);
        Assert.Equal(new DateTime(2026, 8, 26, 21, 0, 0, DateTimeKind.Utc), written.ExpectedWindowEnd);
        Assert.Equal("A programme", written.SnapshotName);
        Assert.Equal("What it is about", written.SnapshotSummary);
        Assert.Equal("adapter0", written.TunerDeviceId!.Value);
        Assert.Equal($"{written.Id.Wire}.ts", written.FileName.Value);
        Assert.True(written.IsInFlight);
        Assert.Equal("Recording", await Read(airing, "composite_state"));
    }

    [Fact]
    public async Task ARootWithNoRoomLeftIsWrittenIntoARowTheDatabaseTakes()
    {
        await Clear();
        await Plan(51401, ReservationState.Scheduled);
        var driver = new RecordingDriver { FreeBytes = 0 };

        await using ServiceProvider container = Container(driver);

        await using (AsyncServiceScope scope = container.CreateAsyncScope())
        {
            Assert.Single((await Round(scope).RunAsync(CancellationToken.None)).Started);
        }

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        Recording written = await Store(reading).Set<Recording>().SingleAsync();
        OutcomeDetail reason = Assert.Single(written.OutcomeDetail);

        Assert.Equal(RecordingFault.RefusedByDiskPrecheck, reason.Fault);
        Assert.Equal(Airs, reason.NoticedAt);
        Assert.Equal(string.Empty, reason.Note);
        Assert.True(written.IsInFlight);
    }

    [Fact(DisplayName = "5.2: a recording that went to another disk than the fixed one is a row the database takes, on the disk that took it, with why")]
    public async Task ARecordingThatWentToAnotherDiskThanTheFixedOneIsARowTheDatabaseTakes()
    {
        await Clear();
        await Plan(51601, ReservationState.Scheduled);
        await Execute(
            """
            INSERT INTO recording_disk (name, folder, in_use, fixed, changed_at) VALUES
                ('primary', NULL, false, false, now()),
                ('disk-a-0000000a', 'shelf-a', true, true, now()),
                ('disk-b-0000000b', 'shelf-b', true, false, now())
            """);
        var driver = new RecordingDriver
        {
            Roots =
            [
                new Puppis.Contracts.StorageRootDto { Name = "disk-a-0000000a" },
                new Puppis.Contracts.StorageRootDto
                {
                    Name = "disk-b-0000000b",
                    FreeBytes = 900_000_000_000L,
                    TotalBytes = 1_000_000_000_000L,
                    Writable = true,
                },
            ],
        };

        await using ServiceProvider container = Container(driver);

        await using (AsyncServiceScope scope = container.CreateAsyncScope())
        {
            Assert.Single((await Round(scope).RunAsync(CancellationToken.None)).Started);
        }

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        Recording written = await Store(reading).Set<Recording>().SingleAsync();
        OutcomeDetail reason = Assert.Single(written.OutcomeDetail);

        Assert.Equal("disk-b-0000000b", written.OutputRoot.Value);
        Assert.Equal("disk-b-0000000b", Assert.Single(driver.Started).OutputRoot);
        Assert.Equal(RecordingFault.FixedDiskNotUsed, reason.Fault);
        Assert.Equal(nameof(DiskPassedOver.Unmeasured), reason.Note);
        Assert.True(written.IsInFlight);
    }

    [Fact(DisplayName = "6: a start every disk refused leaves no row and no line, and the reservation as it was, for the next tick")]
    public async Task AStartEveryDiskRefusedLeavesTheReservationAsItWasForTheNextTick()
    {
        await Clear();
        ReservationId airing = await Plan(51701, ReservationState.Scheduled);
        var driver = new RecordingDriver
        {
            RefusesToStart = Carina.Domain.Driver.DriverCall<Puppis.Contracts.SessionSnapshot>.Refused(
                new Puppis.Contracts.DriverProblem("outputUnavailable", [])),
        };

        await using ServiceProvider container = Container(driver);

        await using (AsyncServiceScope scope = container.CreateAsyncScope())
        {
            RecordingRun run = await Round(scope).RunAsync(CancellationToken.None);

            Assert.Empty(run.Started);
            Assert.Equal(DiskPassedOver.NotWritable, Assert.Single(run.Refused).Disk);
        }

        Assert.Equal(0L, await Count("SELECT count(*) FROM recording"));
        Assert.Equal(0L, await Count("SELECT count(*) FROM reservation_outcome"));
        Assert.Null(await Read(airing, "started_at"));
        Assert.Equal("Scheduled", await Read(airing, "composite_state"));

        driver.RefusesToStart = null;

        await using AsyncServiceScope next = container.CreateAsyncScope();

        Assert.Single((await Round(next).RunAsync(CancellationToken.None)).Started);
        Assert.Equal(1L, await Count("SELECT count(*) FROM recording"));
    }

    [Fact]
    public async Task AReservationTheDriverWouldNotTakeIsLeftForTheNextTick()
    {
        await Clear();
        ReservationId airing = await Plan(51301, ReservationState.Scheduled);
        var driver = new RecordingDriver
        {
            RefusesToStart = Carina.Domain.Driver.DriverCall<Puppis.Contracts.SessionSnapshot>.Refused(
                new Puppis.Contracts.DriverProblem("noDeviceFree", [])),
        };

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        RecordingRun run = await Round(scope).RunAsync(CancellationToken.None);

        Assert.Empty(run.Started);
        Assert.Equal(0L, await Count("SELECT count(*) FROM recording"));
        Assert.Null(await Read(airing, "started_at"));
        Assert.Equal("Scheduled", await Read(airing, "composite_state"));
        Assert.Equal("Competing", await Outcome(airing, "kind"));
        Assert.Equal("[\"TunerContended\"]", await Outcome(airing, "faults"));
    }

    [Fact]
    public async Task ATunerThatWouldNotLockIsWrittenIntoTheLedgerAsOneOfTheFour()
    {
        await Clear();
        ReservationId airing = await Plan(51501, ReservationState.Scheduled);
        var driver = new RecordingDriver
        {
            RefusesToStart = Carina.Domain.Driver.DriverCall<Puppis.Contracts.SessionSnapshot>.Refused(
                new Puppis.Contracts.DriverProblem("noLock", [])),
        };

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).RunAsync(CancellationToken.None);
        await Round(scope).RunAsync(CancellationToken.None);

        Assert.Equal(1L, await Count("SELECT count(*) FROM reservation_outcome"));
        Assert.Equal("TuneFailure", await Outcome(airing, "kind"));
        Assert.Equal("NoLock", await Outcome(airing, "tune_failure"));
        Assert.Equal("[\"TuneFailed\"]", await Outcome(airing, "faults"));
    }

    private ServiceProvider Container(RecordingDriver driver, Action<IServiceCollection>? also = null)
        => database.Infrastructure(replace =>
        {
            replace.AddSingleton<IDriverClient>(driver);
            replace.AddSingleton<TimeProvider>(new HeldTick(Airs));
            replace.AddSingleton(Settings);
            replace.AddSingleton<IServiceTuningDirectory>(new ResolvedTuning(TuningResolution.Tunable(
                new CandidateChannelId(Guid.NewGuid()),
                TuningParameters.Terrestrial(27),
                impaired: false)));
            replace.AddSingleton<ITuneFailureReporter>(new RememberedTuneReports());
            also?.Invoke(replace);
        });

    private static RecordingRound Round(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<RecordingRound>();

    private static CarinaDbContext Store(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

    private static async Task<bool> ClaimElsewhereAsync(ServiceProvider elsewhere, ReservationId airing)
    {
        await using AsyncServiceScope scope = elsewhere.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IReservationRecordingContract>()
            .ClaimAsync(airing, Airs, CancellationToken.None);
    }

    private async Task<ReservationId> Plan(int eventId, ReservationState state)
    {
        var id = Guid.NewGuid();

        await Execute(
            $"""
            INSERT INTO reservation (
                id, network_id, service_id, event_id, programme_start_at, rule_id, priority,
                start_at, end_at, end_at_confirmed, margin_before, margin_after,
                snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres,
                snapshot_audio, snapshot_sounds, captured_at,
                epg_diverged, epg_diverged_detail, epg_missing, acknowledged_at,
                broadcast_group_key, broadcast_group_role, state, started_at, recording_outcome, created_at)
            VALUES (
                '{id}', 32736, 1024, {eventId}, '{Sql(Airs)}', NULL, 10,
                '{Sql(Airs)}', '{Sql(Airs.AddHours(1))}', true, 0, 0,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, '{Sql(Made)}',
                false, '[]'::jsonb, false, NULL,
                NULL, 'Standalone', '{state}', NULL, NULL, '{Sql(Made)}')
            """);

        return new ReservationId(id);
    }

    private static string Sql(DateTime at) => at.ToString("yyyy-MM-dd HH:mm:sszzz", null);

    private async Task Clear()
    {
        await Execute("DELETE FROM recording");
        await Execute("DELETE FROM recording_disk");
        await Execute("DELETE FROM reservation_outcome");
        await Execute("DELETE FROM reservation");
    }

    private async Task Execute(string sql)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> Count(string sql)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);

        return Convert.ToInt64(await command.ExecuteScalarAsync(), null);
    }

    private async Task<object?> Read(ReservationId id, string column)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT {column} FROM reservation WHERE id = '{id.Value}'",
            connection);
        object? read = await command.ExecuteScalarAsync();

        return read is DBNull ? null : read;
    }

    private async Task<object?> Outcome(ReservationId id, string column)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT {column}::text FROM reservation_outcome WHERE reservation_id = '{id.Value}'",
            connection);
        object? read = await command.ExecuteScalarAsync();

        return read is DBNull ? null : read;
    }

    private sealed class HeldTick(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ClaimedByAnother(IReservationRecordingContract inner, Func<Task<bool>> intruder)
        : IReservationRecordingContract
    {
        public async Task<IReadOnlyList<RecordingTick>> DueAtAsync(
            DateTime at,
            TimeSpan ahead,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<RecordingTick> due = await inner.DueAtAsync(at, ahead, cancellationToken);

            await intruder();

            return due;
        }

        public Task<bool> ClaimAsync(ReservationId id, DateTime at, CancellationToken cancellationToken)
            => inner.ClaimAsync(id, at, cancellationToken);

        public Task<bool> ReleaseAsync(ReservationId id, DateTime claimedAt, CancellationToken cancellationToken)
            => inner.ReleaseAsync(id, claimedAt, cancellationToken);
    }
}

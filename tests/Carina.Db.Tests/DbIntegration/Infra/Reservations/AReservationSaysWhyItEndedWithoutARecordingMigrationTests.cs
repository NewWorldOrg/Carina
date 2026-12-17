using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Reservations;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class AReservationSaysWhyItEndedWithoutARecordingMigrationTests
{
    private const string ScratchDatabase = "carina_ended_without_backfill_test";

    private const string BeforeTheReservationSaidWhy = "20261211194059_AnEncodeGivenUpAsInterruptedIsAFailure";

    private static readonly DateTime Now = new(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Airs = Now.AddDays(-1);

    private static readonly DateTime Settled = Airs.AddHours(2);

    private static readonly DateTime StillToAir = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static int eventId = 4000;

    [Fact]
    public async Task Fr2EveryReservationTheLedgerSaysEndedWithoutARecordingSaysWhyOnItsOwnRow()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);

        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);

        Reservation won = Planned("What was recorded instead");
        Reservation lost = Planned();
        Reservation lostToWhatIsGone = Planned();
        Reservation gaveUpAtTheTuner = Planned();
        Reservation gaveUpOtherwise = Planned();
        Reservation refusedByTheTuner = Planned();
        Reservation missed = Planned();
        Reservation failed = Planned();
        Reservation cutShort = Planned();
        Reservation refusedForASeat = Planned();
        Reservation refusedForASeatWhileOthersRan = Planned();
        Reservation refusedForASeatStillToAir = Planned(airs: StillToAir);
        Reservation refusedForASeatThenRecorded = Planned();
        Reservation refusedForASeatInsideItsMargin = Planned(
            airs: DateTime.UtcNow.AddMinutes(-70),
            marginAfter: Margin.OfSeconds((int)Margin.Longest.TotalSeconds));

        foreach (Reservation settled in new[] { lost, lostToWhatIsGone, gaveUpAtTheTuner, gaveUpOtherwise, refusedByTheTuner, missed })
        {
            settled.Miss();
        }

        await using (CarinaDbContext writing = CarinaDbContextFactory.Create(Scratch()))
        {
            var reservations = new ReservationRepository(writing);

            foreach (Reservation reservation in new[]
                     {
                         won, lost, lostToWhatIsGone, gaveUpAtTheTuner, gaveUpOtherwise, refusedByTheTuner, missed,
                         failed, cutShort, refusedForASeat, refusedForASeatWhileOthersRan, refusedForASeatStillToAir,
                         refusedForASeatThenRecorded, refusedForASeatInsideItsMargin,
                     })
            {
                await reservations.AddAsync(reservation, Cancel);
            }
        }

        await using (NpgsqlConnection settling = await OpenAsync())
        {
            await RecordedAsync(settling, won, "Complete");
            await RecordedAsync(settling, failed, "Failed");
            await RecordedAsync(settling, cutShort, "Truncated");
            await RecordedAsync(settling, refusedForASeatThenRecorded, "Complete");
        }

        await using (CarinaDbContext writing = CarinaDbContextFactory.Create(Scratch()))
        {
            var outcomes = new ReservationOutcomeRepository(writing);

            foreach (ReservationOutcome line in Lines(
                         won,
                         lost,
                         lostToWhatIsGone,
                         gaveUpAtTheTuner,
                         gaveUpOtherwise,
                         refusedByTheTuner,
                         missed,
                         failed,
                         cutShort,
                         refusedForASeat,
                         refusedForASeatWhileOthersRan,
                         refusedForASeatStillToAir,
                         refusedForASeatThenRecorded,
                         refusedForASeatInsideItsMargin))
            {
                await outcomes.AddAsync(line, Cancel);
            }
        }

        await migrator.MigrateAsync(BeforeTheReservationSaidWhy, Cancel);
        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using NpgsqlConnection reading = await OpenAsync();

        Assert.Equal($"Competing|||{won.Id.Value}|What was recorded instead", await EndingAsync(reading, lost));
        Assert.Equal("Competing||||", await EndingAsync(reading, lostToWhatIsGone));
        Assert.Equal("TuneFailure|StreamMismatch|NotTransient||", await EndingAsync(reading, gaveUpAtTheTuner));
        Assert.Equal("RecordingFailure|NoData|AttemptsSpent||", await EndingAsync(reading, gaveUpOtherwise));
        Assert.Equal("TuneFailure|NoLock|||", await EndingAsync(reading, refusedByTheTuner));
        Assert.Equal("Missed||||", await EndingAsync(reading, missed));
        Assert.Equal("RecordingFailure||||", await EndingAsync(reading, failed));
        Assert.Null(await EndingAsync(reading, cutShort));
        Assert.Equal($"Competing|||{won.Id.Value}|What was recorded instead", await EndingAsync(reading, refusedForASeat));
        Assert.Equal("Missed", await StateAsync(reading, refusedForASeat));
        Assert.Equal(
            Airs,
            DateTime.SpecifyKind(
                (DateTime)(await ScalarAsync(
                    reading,
                    $"SELECT ended_without_at FROM reservation WHERE id = '{refusedForASeat.Id.Value}'"))!,
                DateTimeKind.Utc));
        Assert.Equal("Competing||||", await EndingAsync(reading, refusedForASeatWhileOthersRan));
        Assert.Equal("Missed", await StateAsync(reading, refusedForASeatWhileOthersRan));
        Assert.Null(await EndingAsync(reading, refusedForASeatStillToAir));
        Assert.Equal("Scheduled", await StateAsync(reading, refusedForASeatStillToAir));
        Assert.Null(await EndingAsync(reading, refusedForASeatThenRecorded));
        Assert.Equal("Scheduled", await StateAsync(reading, refusedForASeatThenRecorded));
        Assert.Null(await EndingAsync(reading, refusedForASeatInsideItsMargin));
        Assert.Equal("Scheduled", await StateAsync(reading, refusedForASeatInsideItsMargin));
        Assert.Null(await EndingAsync(reading, won));
        Assert.Equal(
            Settled,
            DateTime.SpecifyKind(
                (DateTime)(await ScalarAsync(reading, $"SELECT ended_without_at FROM reservation WHERE id = '{lost.Id.Value}'"))!,
                DateTimeKind.Utc));
    }

    private static IEnumerable<ReservationOutcome> Lines(
        Reservation won,
        Reservation lost,
        Reservation lostToWhatIsGone,
        Reservation gaveUpAtTheTuner,
        Reservation gaveUpOtherwise,
        Reservation refusedByTheTuner,
        Reservation missed,
        Reservation failed,
        Reservation cutShort,
        Reservation refusedForASeat,
        Reservation refusedForASeatWhileOthersRan,
        Reservation refusedForASeatStillToAir,
        Reservation refusedForASeatThenRecorded,
        Reservation refusedForASeatInsideItsMargin)
    {
        yield return Line(lost, ReservationOutcomeKind.Competing, Settled, recordedInstead: [won.Id.Value]);
        yield return Line(lostToWhatIsGone, ReservationOutcomeKind.Competing, Settled, recordedInstead: [Guid.NewGuid()]);

        yield return TuneFailed(gaveUpAtTheTuner, TuneFailureKind.StreamMismatch, Airs);
        yield return ReservationOutcome.RecordGivingUp(
            ReservationOutcomeId.New(),
            gaveUpAtTheTuner,
            RetryGiveUp.NotTransient,
            TuneFailureKind.StreamMismatch,
            Airs.AddMinutes(1));
        yield return Line(gaveUpAtTheTuner, ReservationOutcomeKind.Missed, Settled);

        yield return TuneFailed(gaveUpOtherwise, TuneFailureKind.NoLock, Airs);
        yield return ReservationOutcome.RecordRetry(
            ReservationOutcomeId.New(),
            gaveUpOtherwise,
            RetryAttempt.RefusedAgain(RecordingStartFailure.TheTunerWouldNotTune(TuneFailureKind.NoData)),
            Airs.AddMinutes(5));
        yield return ReservationOutcome.RecordGivingUp(
            ReservationOutcomeId.New(),
            gaveUpOtherwise,
            RetryGiveUp.AttemptsSpent,
            null,
            Airs.AddMinutes(6));
        yield return Line(gaveUpOtherwise, ReservationOutcomeKind.Missed, Settled);

        yield return TuneFailed(refusedByTheTuner, TuneFailureKind.NoLock, Airs);
        yield return Line(refusedByTheTuner, ReservationOutcomeKind.Missed, Settled);

        yield return Line(missed, ReservationOutcomeKind.Missed, Settled);

        yield return Line(failed, ReservationOutcomeKind.RecordingFailure, Settled, RecordingOutcome.Failed);
        yield return Line(cutShort, ReservationOutcomeKind.RecordingFailure, Settled, RecordingOutcome.Truncated);

        yield return RefusedForASeat(refusedForASeat, Airs, [won.Id.Value]);
        yield return RefusedForASeat(refusedForASeatWhileOthersRan, Airs, []);
        yield return RefusedForASeat(refusedForASeatStillToAir, StillToAir, []);
        yield return RefusedForASeat(refusedForASeatThenRecorded, Airs, []);
        yield return RefusedForASeat(refusedForASeatInsideItsMargin, refusedForASeatInsideItsMargin.StartAt, []);
    }

    private static ReservationOutcome RefusedForASeat(Reservation reservation, DateTime at, IReadOnlyList<Guid> recordedInstead)
        => ReservationOutcome.Record(
            ReservationOutcomeId.New(),
            reservation,
            RecordingStartFailure.NoTunerWasFree.Kind,
            null,
            null,
            [RecordingStartFailure.NoTunerWasFree.Fault],
            recordedInstead,
            at);

    private static ReservationOutcome Line(
        Reservation reservation,
        ReservationOutcomeKind kind,
        DateTime at,
        RecordingOutcome? recordingOutcome = null,
        IReadOnlyList<Guid>? recordedInstead = null)
        => ReservationOutcome.Record(
            ReservationOutcomeId.New(),
            reservation,
            kind,
            null,
            recordingOutcome,
            [],
            recordedInstead ?? [],
            at);

    private static ReservationOutcome TuneFailed(Reservation reservation, TuneFailureKind kind, DateTime at)
        => ReservationOutcome.Record(
            ReservationOutcomeId.New(),
            reservation,
            ReservationOutcomeKind.TuneFailure,
            kind,
            null,
            [RecordingFault.TuneFailed],
            [],
            at);

    private static async Task RecordedAsync(NpgsqlConnection connection, Reservation reservation, string outcome)
    {
        await using var writing = new NpgsqlCommand(
            $"""
            UPDATE reservation
            SET started_at = timestamptz '{Airs:yyyy-MM-dd HH:mm:ss}+00', recording_outcome = '{outcome}'
            WHERE id = '{reservation.Id.Value}'
            """,
            connection);

        await writing.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<string?> EndingAsync(NpgsqlConnection connection, Reservation reservation)
        => (string?)await ScalarAsync(
            connection,
            $"""
            SELECT ended_without || '|' || coalesce(ended_without_tune_failure, '') || '|'
                   || coalesce(ended_without_gave_up_because, '') || '|'
                   || coalesce(ended_without_recorded_instead::text, '') || '|'
                   || coalesce(ended_without_recorded_instead_title, '')
            FROM reservation
            WHERE id = '{reservation.Id.Value}'
            """);

    private static async Task<string?> StateAsync(NpgsqlConnection connection, Reservation reservation)
        => (string?)await ScalarAsync(connection, $"SELECT state FROM reservation WHERE id = '{reservation.Id.Value}'");

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var reading = new NpgsqlCommand(sql, connection);
        object? read = await reading.ExecuteScalarAsync(Cancel);

        return read is DBNull ? null : read;
    }

    private static Reservation Planned(string name = "A programme", DateTime? airs = null, Margin? marginAfter = null)
    {
        ProgrammeRef programme = new(
            new NetworkId(32001),
            new ServiceId(1024),
            new EventId(Interlocked.Increment(ref eventId)),
            airs ?? Airs);

        return Reservation.Plan(
            ReservationId.New(),
            programme,
            null,
            Priority.Default,
            programme.StartsAt,
            programme.StartsAt.AddHours(1),
            true,
            Margin.None,
            marginAfter ?? Margin.None,
            new ProgrammeSnapshot(
                name,
                "What it is about",
                string.Empty,
                [],
                Now,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            Now);
    }

    private static async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(Scratch());
        await connection.OpenAsync(Cancel);

        return connection;
    }

    private static string Scratch()
    {
        string? configured = Environment.GetEnvironmentVariable(CarinaDbContextFactory.ConnectionStringVariable);

        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"DbIntegration tests need {CarinaDbContextFactory.ConnectionStringVariable} pointing at the compose db service.");
        }

        return new NpgsqlConnectionStringBuilder(configured) { Database = ScratchDatabase }.ConnectionString;
    }
}

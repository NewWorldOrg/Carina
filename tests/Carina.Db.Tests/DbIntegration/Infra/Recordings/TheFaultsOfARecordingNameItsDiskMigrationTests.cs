using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Recordings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheFaultsOfARecordingNameItsDiskMigrationTests
{
    private const string ScratchDatabase = "carina_faults_name_the_disk_test";

    private const string BeforeTheFaultsNamedTheDisk = "20261231221742_RecordingsAreKeptOnSeveralDisks";

    private const string Airs = "timestamptz '2026-08-24 20:00:00+00'";

    private const string Ends = "timestamptz '2026-08-24 21:00:00+00'";

    private const string BrokenByTheDisk =
        """[{"fault": "StorageUnavailable", "occurredAt": "2026-08-24T20:10:00Z", "resumedAt": "2026-08-24T20:10:05Z"}, {"fault": "TunerContended", "occurredAt": "2026-08-24T20:20:00Z", "resumedAt": "2026-08-24T20:20:05Z"}]""";

    private const string BrokenByTheDriver =
        """[{"fault": "DriverLost", "occurredAt": "2026-08-24T20:10:00Z", "resumedAt": "2026-08-24T20:10:05Z"}, {"fault": "TunerContended", "occurredAt": "2026-08-24T20:20:00Z", "resumedAt": "2026-08-24T20:20:05Z"}]""";

    private const string StillBrokenByTheDisk =
        """[{"fault": "StorageUnavailable", "occurredAt": "2026-08-24T20:10:00Z", "resumedAt": null}]""";

    private const string StillBrokenByTheDriver =
        """[{"fault": "DriverLost", "occurredAt": "2026-08-24T20:10:00Z", "resumedAt": null}]""";

    private const string ByHand =
        """{"fault": "StoppedByHand", "tuneFailure": null, "note": "made up by somebody", "noticedAt": "2026-08-24T20:30:00Z"}""";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly string[] OffTheFixedDisk =
    [
        "FixedDiskNotFound",
        "FixedDiskUnmeasured",
        "FixedDiskNotWritable",
        "FixedDiskShortOfRoom",
        "FixedDiskStartUnanswered",
    ];

    [Fact(DisplayName = "the three lists take the two faults of a disk once the migration is applied, and refused them before it")]
    public async Task TheThreeListsTakeTheTwoFaultsOnceTheMigrationIsApplied()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheFaultsNamedTheDisk, Cancel);

        await using (NpgsqlConnection before = await OpenAsync())
        {
            Assert.Equal(
                "ck_recording_history",
                (await RefusedAsync(() => RecordAsync(before, Guid.NewGuid(), 4101, BrokenByTheDisk, Reasons("ShortOfTheWindow")))).ConstraintName);
            Assert.Equal(
                "ck_recording_reasons",
                (await RefusedAsync(() => RecordAsync(before, Guid.NewGuid(), 4102, "[]", Reasons("FixedDiskNotFound")))).ConstraintName);
            Assert.Equal(
                "ck_reservation_outcome_faults",
                (await RefusedAsync(() => LineAsync(before, Guid.NewGuid(), """["StorageUnavailable"]"""))).ConstraintName);
            Assert.Equal(
                "ck_recording_history",
                (await RefusedAsync(() => RecordAsync(before, Guid.NewGuid(), 4105, Broken("UnconfirmedByDiskPrecheck"), Reasons("ShortOfTheWindow")))).ConstraintName);
            Assert.Equal(
                "ck_recording_reasons",
                (await RefusedAsync(() => RecordAsync(before, Guid.NewGuid(), 4106, "[]", Reasons("UnconfirmedByDiskPrecheck")))).ConstraintName);
            Assert.Equal(
                "ck_reservation_outcome_faults",
                (await RefusedAsync(() => LineAsync(before, Guid.NewGuid(), """["UnconfirmedByDiskPrecheck"]"""))).ConstraintName);
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection after = await OpenAsync())
        {
            await RecordAsync(after, Guid.NewGuid(), 4103, BrokenByTheDisk, Reasons([.. OffTheFixedDisk, "StorageUnavailable"]));
            await LineAsync(
                after,
                Guid.NewGuid(),
                """["StorageUnavailable", "FixedDiskNotFound", "FixedDiskUnmeasured", "FixedDiskNotWritable", "FixedDiskShortOfRoom", "FixedDiskStartUnanswered"]""");

            await RecordAsync(after, Guid.NewGuid(), 4107, Broken("UnconfirmedByDiskPrecheck"), Reasons("UnconfirmedByDiskPrecheck", "ShortOfTheWindow"));
            await LineAsync(after, Guid.NewGuid(), """["UnconfirmedByDiskPrecheck", "ShortOfTheWindow"]""");

            Assert.Equal(
                "ck_recording_history",
                (await RefusedAsync(() => RecordAsync(after, Guid.NewGuid(), 4104, Broken("FixedDiskNotWritable"), Reasons("ShortOfTheWindow")))).ConstraintName);
        }

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "going back to the older application rewrites a write that failed as a lost driver, drops the note of the fixed disk, and leaves the rest of each row and the table of disks as they were")]
    public async Task GoingBackRewritesWhatTheOlderApplicationCannotRead()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);

        Guid written = Guid.NewGuid();
        Guid untouched = Guid.NewGuid();
        Guid line = Guid.NewGuid();
        Guid lineOfBoth = Guid.NewGuid();
        Guid lineUntouched = Guid.NewGuid();
        string restOfTheRecording;
        string untouchedBefore;
        string restOfTheLine;

        await using (NpgsqlConnection writing = await OpenAsync())
        {
            await RecordAsync(
                writing,
                written,
                4111,
                BrokenByTheDisk,
                Reasons("FixedDiskShortOfRoom", "StorageUnavailable", "ShortOfTheWindow"));
            await RecordAsync(writing, untouched, 4112, BrokenByTheDriver, Reasons("RefusedByDiskPrecheck", "ShortOfTheWindow"));
            await LineAsync(writing, line, """["FixedDiskUnmeasured", "StorageUnavailable", "ShortOfTheWindow"]""");
            await LineAsync(writing, lineOfBoth, """["DriverLost", "StorageUnavailable"]""");
            await LineAsync(writing, lineUntouched, """["DriverLost", "ShortOfTheWindow"]""");
            await ScalarAsync(
                writing,
                "INSERT INTO recording_disk (name, folder, in_use, fixed, changed_at) VALUES ('made-up-1a2b3c4d', 'made-up', true, false, now()) RETURNING name");

            restOfTheRecording = await RestAsync(writing, "recording", written, "interruptions", "outcome_detail");
            untouchedBefore = await RestAsync(writing, "recording", untouched);
            restOfTheLine = await RestAsync(writing, "reservation_outcome", line, "faults");
        }

        await migrator.MigrateAsync(BeforeTheFaultsNamedTheDisk, Cancel);

        await using (NpgsqlConnection back = await OpenAsync())
        {
            Assert.True(await HoldsAsync(back, "recording", written, "interruptions", BrokenByTheDriver));
            Assert.True(await HoldsAsync(back, "recording", written, "outcome_detail", Reasons("DriverLost", "ShortOfTheWindow")));
            Assert.Equal(restOfTheRecording, await RestAsync(back, "recording", written, "interruptions", "outcome_detail"));
            Assert.Equal(untouchedBefore, await RestAsync(back, "recording", untouched));
            Assert.True(await HoldsAsync(back, "reservation_outcome", line, "faults", """["DriverLost", "ShortOfTheWindow"]"""));
            Assert.Equal(restOfTheLine, await RestAsync(back, "reservation_outcome", line, "faults"));
            Assert.True(await HoldsAsync(back, "reservation_outcome", lineOfBoth, "faults", """["DriverLost"]"""));
            Assert.True(await HoldsAsync(back, "reservation_outcome", lineUntouched, "faults", """["DriverLost", "ShortOfTheWindow"]"""));
            Assert.Equal("made-up", await ScalarAsync(back, "SELECT folder FROM recording_disk WHERE name = 'made-up-1a2b3c4d'"));
            Assert.Equal(
                "ck_recording_history",
                (await RefusedAsync(() => RecordAsync(back, Guid.NewGuid(), 4113, BrokenByTheDisk, Reasons("ShortOfTheWindow")))).ConstraintName);
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection again = await OpenAsync())
        {
            await RecordAsync(again, Guid.NewGuid(), 4114, BrokenByTheDisk, Reasons("FixedDiskNotFound"));
        }

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "9.1: going back does not fail on a recording that names no tuner: a write that failed stays a lost driver where it broke the recording, and among the reasons, which the older application ties to a tuner, it becomes a stop nobody asked for")]
    public async Task GoingBackDoesNotFailOnARecordingThatNamesNoTuner()
    {
        Guid withoutATuner = Guid.NewGuid();
        Guid withATuner = Guid.NewGuid();
        string rest = string.Empty;

        await ThereAndBackAsync(
            async writing =>
            {
                await RecordAsync(
                    writing,
                    withoutATuner,
                    4121,
                    StillBrokenByTheDisk,
                    Reasons("StorageUnavailable", "ShortOfTheWindow"),
                    tuner: null);
                await RecordAsync(writing, withATuner, 4122, StillBrokenByTheDisk, Reasons("StorageUnavailable"));
                rest = await RestAsync(writing, "recording", withoutATuner, "interruptions", "outcome_detail");
            },
            async back =>
            {
                Assert.True(await HoldsAsync(back, "recording", withoutATuner, "interruptions", StillBrokenByTheDriver));
                Assert.True(await HoldsAsync(back, "recording", withoutATuner, "outcome_detail", Reasons("StoppedUnasked", "ShortOfTheWindow")));
                Assert.Equal(rest, await RestAsync(back, "recording", withoutATuner, "interruptions", "outcome_detail"));
                Assert.True(await HoldsAsync(back, "recording", withATuner, "outcome_detail", Reasons("DriverLost")));
            });
    }

    [Fact(DisplayName = "9.1: going back does not fail on a recording that did not come out whole and whose only reason is the fixed disk: each of the five stays as the one reason about a disk the older application has")]
    public async Task GoingBackDoesNotFailOnARecordingWhoseOnlyReasonIsTheFixedDisk()
    {
        Guid[] onlyTheFixedDisk = [.. OffTheFixedDisk.Select(_ => Guid.NewGuid())];
        Guid twice = Guid.NewGuid();

        await ThereAndBackAsync(
            async writing =>
            {
                for (int index = 0; index < OffTheFixedDisk.Length; index++)
                {
                    await RecordAsync(writing, onlyTheFixedDisk[index], 4130 + index, "[]", Reasons(OffTheFixedDisk[index]), tuner: null);
                }

                await RecordAsync(writing, twice, 4135, "[]", Reasons("FixedDiskNotFound", "FixedDiskShortOfRoom"), outcome: "Failed");
            },
            async back =>
            {
                foreach (Guid kept in onlyTheFixedDisk)
                {
                    Assert.True(await HoldsAsync(back, "recording", kept, "outcome_detail", Reasons("RefusedByDiskPrecheck")));
                }

                Assert.True(await HoldsAsync(back, "recording", twice, "outcome_detail", Reasons("RefusedByDiskPrecheck")));
            });
    }

    [Fact(DisplayName = "9.1: going back drops the note of the fixed disk from a recording still running, one that came out whole, one stopped by hand and one that has another reason, and from a line that named nothing else, and going forward again takes what was left")]
    public async Task GoingBackDropsTheNoteOfTheFixedDiskWhereSomethingElseExplainsTheRow()
    {
        Guid running = Guid.NewGuid();
        Guid whole = Guid.NewGuid();
        Guid byHand = Guid.NewGuid();
        Guid shortAsWell = Guid.NewGuid();
        Guid lineOfTheDiskAlone = Guid.NewGuid();
        Guid lineOfTheWrite = Guid.NewGuid();

        await ThereAndBackAsync(
            async writing =>
            {
                await RecordAsync(writing, running, 4141, "[]", Reasons("FixedDiskNotFound"), outcome: null, tuner: null);
                await RecordAsync(writing, whole, 4142, "[]", Reasons("FixedDiskUnmeasured"), outcome: "Complete");
                await RecordAsync(writing, byHand, 4143, "[]", $"[{Reason("FixedDiskNotWritable")}, {ByHand}]");
                await RecordAsync(writing, shortAsWell, 4144, "[]", Reasons("RefusedByDiskPrecheck", "FixedDiskShortOfRoom"));
                await LineAsync(writing, lineOfTheDiskAlone, """["FixedDiskNotFound", "FixedDiskShortOfRoom", "FixedDiskStartUnanswered"]""");
                await LineAsync(writing, lineOfTheWrite, """["StorageUnavailable"]""");
            },
            async back =>
            {
                Assert.True(await HoldsAsync(back, "recording", running, "outcome_detail", "[]"));
                Assert.True(await HoldsAsync(back, "recording", whole, "outcome_detail", "[]"));
                Assert.True(await HoldsAsync(back, "recording", byHand, "outcome_detail", $"[{ByHand}]"));
                Assert.True(await HoldsAsync(back, "recording", shortAsWell, "outcome_detail", Reasons("RefusedByDiskPrecheck")));
                Assert.True(await HoldsAsync(back, "reservation_outcome", lineOfTheDiskAlone, "faults", "[]"));
                Assert.True(await HoldsAsync(back, "reservation_outcome", lineOfTheWrite, "faults", """["DriverLost"]"""));
            });
    }

    [Fact(DisplayName = "9.1: going back rewrites a disk the precheck could not confirm as the one reason about a precheck the older application has, where it is among the reasons, where it broke the recording and on a line, once where the line names both, and going forward again takes what is there")]
    public async Task GoingBackRewritesADiskThePrecheckCouldNotConfirmAsTheReasonTheOlderApplicationHas()
    {
        Guid started = Guid.NewGuid();
        Guid running = Guid.NewGuid();
        Guid broken = Guid.NewGuid();
        Guid offTheFixedDiskAsWell = Guid.NewGuid();
        Guid line = Guid.NewGuid();
        Guid lineOfBoth = Guid.NewGuid();
        string rest = string.Empty;

        await ThereAndBackAsync(
            async writing =>
            {
                await RecordAsync(writing, started, 4151, "[]", Reasons("UnconfirmedByDiskPrecheck", "ShortOfTheWindow"), tuner: null);
                await RecordAsync(writing, running, 4152, "[]", Reasons("UnconfirmedByDiskPrecheck"), outcome: null, tuner: null);
                await RecordAsync(writing, broken, 4153, Broken("UnconfirmedByDiskPrecheck"), Reasons("ShortOfTheWindow"));
                await RecordAsync(writing, offTheFixedDiskAsWell, 4154, "[]", Reasons("FixedDiskNotFound", "UnconfirmedByDiskPrecheck"), tuner: null);
                await LineAsync(writing, line, """["UnconfirmedByDiskPrecheck", "ShortOfTheWindow"]""");
                await LineAsync(writing, lineOfBoth, """["RefusedByDiskPrecheck", "UnconfirmedByDiskPrecheck", "FixedDiskShortOfRoom"]""");
                rest = await RestAsync(writing, "recording", started, "outcome_detail");
            },
            async back =>
            {
                Assert.True(await HoldsAsync(back, "recording", started, "outcome_detail", Reasons("RefusedByDiskPrecheck", "ShortOfTheWindow")));
                Assert.Equal(rest, await RestAsync(back, "recording", started, "outcome_detail"));
                Assert.True(await HoldsAsync(back, "recording", running, "outcome_detail", Reasons("RefusedByDiskPrecheck")));
                Assert.True(await HoldsAsync(back, "recording", broken, "interruptions", Broken("RefusedByDiskPrecheck")));
                Assert.True(await HoldsAsync(back, "recording", offTheFixedDiskAsWell, "outcome_detail", Reasons("RefusedByDiskPrecheck")));
                Assert.True(await HoldsAsync(back, "reservation_outcome", line, "faults", """["RefusedByDiskPrecheck", "ShortOfTheWindow"]"""));
                Assert.True(await HoldsAsync(back, "reservation_outcome", lineOfBoth, "faults", """["RefusedByDiskPrecheck"]"""));
            });
    }

    private static async Task ThereAndBackAsync(Func<NpgsqlConnection, Task> writes, Func<NpgsqlConnection, Task> reads)
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);
        string written;

        await using (NpgsqlConnection writing = await OpenAsync())
        {
            await writes(writing);
            written = (await ScalarAsync(writing, "SELECT count(*)::text FROM recording"))!;
        }

        await migrator.MigrateAsync(BeforeTheFaultsNamedTheDisk, Cancel);

        await using (NpgsqlConnection back = await OpenAsync())
        {
            await reads(back);
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection again = await OpenAsync())
        {
            Assert.Equal(written, await ScalarAsync(again, "SELECT count(*)::text FROM recording"));
            await RecordAsync(again, Guid.NewGuid(), 4199, StillBrokenByTheDisk, Reasons("FixedDiskNotWritable"), tuner: null);
        }

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static string Broken(string fault)
        => $$"""[{"fault": "{{fault}}", "occurredAt": "2026-08-24T20:10:00Z", "resumedAt": "2026-08-24T20:10:05Z"}]""";

    private static string Reasons(params string[] faults)
        => $"[{string.Join(", ", faults.Select(Reason))}]";

    private static string Reason(string fault)
        => $$"""{"fault": "{{fault}}", "tuneFailure": null, "note": "", "noticedAt": "2026-08-24T21:00:00Z"}""";

    private static async Task<bool> HoldsAsync(NpgsqlConnection connection, string table, Guid id, string column, string expected)
        => await ScalarAsync(connection, $"SELECT ({column} = '{expected}'::jsonb)::text FROM {table} WHERE id = '{id}'") is "true";

    private static async Task<PostgresException> RefusedAsync(Func<Task> writing)
    {
        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(writing);

        Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);

        return refusal;
    }

    private static async Task RecordAsync(
        NpgsqlConnection connection,
        Guid id,
        int eventId,
        string interruptions,
        string detail,
        string? outcome = "Truncated",
        string? tuner = "made-up-0")
    {
        int resumes = interruptions.Split("\"resumedAt\": \"").Length - 1;

        await using NpgsqlCommand writing = new(
            $"""
            INSERT INTO recording (
                id, reservation_id, network_id, service_id, event_id, programme_start_at,
                output_root, file_name, file_size_observed, observed_at,
                started_at_actual, stopped_at_actual, aborted_at,
                written_duration_ms, resume_count, interruptions,
                expected_window_start, expected_window_end, promised_window_end,
                recording_outcome, outcome_detail,
                scrambled_packets, eovf_count, measured_updated_at,
                snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres,
                snapshot_audio, snapshot_sounds, captured_at,
                broadcast_group_key, broadcast_group_role,
                cc_measured, cc_dropped_packets, cc_total_packets,
                pcr_anchor, drop_positions, pcr_reanchors, tuner_device_id, thumbnail_state)
            VALUES (
                '{id}', NULL, 47101, 1024, {eventId}, {Airs},
                'bulk', '{id:N}.m2ts', 1000, {Ends},
                {Airs}, {(outcome is null ? "NULL" : Ends)}, {Ends},
                0, {resumes}, '{interruptions}'::jsonb,
                {Airs}, {Ends}, {Ends},
                {Quoted(outcome)}, '{detail}'::jsonb,
                0, 0, NULL,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {Airs},
                NULL, 'Standalone',
                false, NULL, NULL,
                NULL, '[]'::jsonb, '[]'::jsonb, {Quoted(tuner)}, 'Pending')
            """,
            connection);

        await writing.ExecuteNonQueryAsync(Cancel);
    }

    private static string Quoted(string? value)
        => value is null ? "NULL" : $"'{value}'";

    private static async Task LineAsync(NpgsqlConnection connection, Guid id, string faults)
    {
        await using NpgsqlCommand writing = new(
            $"""
            INSERT INTO reservation_outcome (
                id, reservation_id, network_id, service_id, event_id, programme_start_at,
                snapshot_name, effective_start_at, effective_end_at, priority, rule_id,
                kind, tune_failure, recording_outcome, faults, recorded_instead, occurred_at,
                retry_result, gave_up_because)
            VALUES (
                '{id}', '{Guid.NewGuid()}', 47101, 1024, 4001, {Airs},
                'A programme', {Airs}, {Ends}, 50, NULL,
                'RecordingFailure', NULL, 'Failed', '{faults}'::jsonb, '[]'::jsonb, {Ends},
                NULL, NULL)
            """,
            connection);

        await writing.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<string> RestAsync(NpgsqlConnection connection, string table, Guid id, params string[] without)
    {
        string rest = string.Concat(without.Select(column => $" - '{column}'"));

        return (await ScalarAsync(connection, $"SELECT (to_jsonb({table}){rest})::text FROM {table} WHERE id = '{id}'"))!;
    }

    private static async Task<string?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand reading = new(sql, connection);
        object? read = await reading.ExecuteScalarAsync(Cancel);

        return read is null or DBNull ? null : (string)read;
    }

    private static async Task<NpgsqlConnection> OpenAsync()
    {
        NpgsqlConnection connection = new(Scratch());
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

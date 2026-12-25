using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Recordings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheLengthOfARecordingReachesItsEndMigrationTests
{
    private const string ScratchDatabase = "carina_recording_length_test";

    private const string BeforeTheLengthReachedTheEnd = "20261223124615_ChaptersAreDecidedWhenTheirDetectionWasBegun";

    private const string Began = "timestamptz '2026-08-24 20:00:00+00'";

    private const string Ended = "timestamptz '2026-08-24 20:30:00.75+00'";

    private const string AskedLater = "timestamptz '2026-08-24 20:30:03+00'";

    private const string AskedSooner = "timestamptz '2026-08-24 20:29:59+00'";

    private const string Closed = "timestamptz '2026-08-24 20:30:09+00'";

    private const string Missed = """[{"from": "2026-08-24T20:10:00Z", "until": "2026-08-24T20:10:05Z"}]""";

    private const string Resumed = """[{"fault": "DriverLost", "occurredAt": "2026-08-24T20:10:00Z", "resumedAt": "2026-08-24T20:10:05Z"}]""";

    private const long ToTheEnd = 1_800_750;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-KD-002: the length of a recording that ran to its end is moved to that end, whatever its outcome, and nothing else on its row is")]
    public async Task TheLengthOfARecordingThatRanToItsEndIsMovedThere()
    {
        IReadOnlyList<Moved> moved = await MigratedAsync(
            [
                new Row(ToTheEnd - 1),
                new Row(ToTheEnd - 8_438),
                new Row(ToTheEnd - 11_000),
                new Row(ToTheEnd - 8_438) { Detail = Reason("ScramblingUnresolved") },
                new Row(ToTheEnd - 8_438) { Outcome = "Truncated", Detail = Reason("ShortOfTheWindow") },
            ]);

        Assert.All(moved, row => Assert.Equal(ToTheEnd, row.Written));
        Assert.All(moved, row => Assert.Equal(row.RestBefore, row.RestAfter));
    }

    [Fact(DisplayName = "BR-KD-002: the length is moved to the end of the window or to the stop asked for, whichever came first")]
    public async Task TheLengthIsMovedToTheWindowsEndOrToTheStopWhicheverCameFirst()
    {
        IReadOnlyList<Moved> moved = await MigratedAsync(
            [
                new Row(ToTheEnd - 8_438) { AbortedAt = AskedLater },
                new Row(ToTheEnd - 8_438) { AbortedAt = AskedSooner },
                new Row(ToTheEnd) { AbortedAt = AskedLater },
                new Row(ToTheEnd + 1_000) { AbortedAt = AskedLater },
                new Row(ToTheEnd - 11_001) { AbortedAt = AskedLater },
            ]);

        Assert.Equal([ToTheEnd, 1_799_000, ToTheEnd, ToTheEnd + 1_000, ToTheEnd - 11_001], moved.Select(row => row.Written));
    }

    [Fact(DisplayName = "BR-KD-002: a recording already as long as its end, longer than it, or short by more than the wait for a watch is left alone")]
    public async Task ALengthThatIsNotShortByTheWaitForAWatchIsLeftAlone()
        => await LeftAloneAsync(
            [
                new Row(ToTheEnd),
                new Row(ToTheEnd + 2_000),
                new Row(ToTheEnd - 11_001),
                new Row(0),
            ]);

    [Fact(DisplayName = "BR-KD-002: a recording still running, never asked to stop, stopped by hand, resumed or missing a stretch is left alone")]
    public async Task ARecordingThatDidNotSimplyRunToItsEndIsLeftAlone()
        => await LeftAloneAsync(
            [
                new Row(ToTheEnd - 5_000) { Outcome = null },
                new Row(ToTheEnd - 5_000) { Outcome = "Truncated", AbortedAt = "NULL", Detail = Reason("StoppedUnasked") },
                new Row(ToTheEnd - 5_000) { Outcome = "Truncated", Detail = Reason("StoppedByHand") },
                new Row(ToTheEnd - 5_000) { Outcome = "Truncated", Detail = Reason("StoppedByHand", "ShortOfTheWindow") },
                new Row(ToTheEnd - 5_000) { Resumes = 1, Interruptions = Resumed },
                new Row(ToTheEnd - 5_000) { Gaps = Missed, MissedMs = 5_000 },
            ]);

    [Fact(DisplayName = "BR-KD-002: going back leaves the lengths where they were moved")]
    public async Task GoingBackLeavesTheLengthsWhereTheyWereMoved()
    {
        Moved moved = Assert.Single(await MigratedAsync([new Row(ToTheEnd - 8_438)], andBack: true));

        Assert.Equal(ToTheEnd, moved.Written);
        Assert.Equal(moved.RestBefore, moved.RestAfter);
    }

    private static async Task LeftAloneAsync(IReadOnlyList<Row> rows)
    {
        IReadOnlyList<Moved> moved = await MigratedAsync(rows);

        Assert.Equal(rows.Select(row => row.Written), moved.Select(row => row.Written));
        Assert.All(moved, row => Assert.Equal(row.RestBefore, row.RestAfter));
    }

    private static string Reason(params string[] faults)
        => $"[{string.Join(", ", faults.Select(Entry))}]";

    private static string Entry(string fault)
        => $$"""{"fault": "{{fault}}", "tuneFailure": null, "note": "", "noticedAt": "2026-08-24T20:30:09Z"}""";

    private static async Task<IReadOnlyList<Moved>> MigratedAsync(IReadOnlyList<Row> rows, bool andBack = false)
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheLengthReachedTheEnd, Cancel);

        List<Guid> ids = [.. rows.Select(_ => Guid.NewGuid())];
        List<string> before = [];

        await using (NpgsqlConnection writing = await OpenAsync())
        {
            foreach ((Row row, int index) in rows.Select((row, index) => (row, index)))
            {
                await WriteAsync(writing, ids[index], 4001 + index, row);
                before.Add(await RestAsync(writing, ids[index]));
            }
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        if (andBack)
        {
            await migrator.MigrateAsync(BeforeTheLengthReachedTheEnd, Cancel);
        }

        List<Moved> moved = [];

        await using (NpgsqlConnection reading = await OpenAsync())
        {
            foreach ((Guid id, string rest) in ids.Zip(before))
            {
                moved.Add(new Moved(await WrittenAsync(reading, id), rest, await RestAsync(reading, id)));
            }
        }

        await context.Database.EnsureDeletedAsync(Cancel);

        return moved;
    }

    private static async Task<long> WrittenAsync(NpgsqlConnection connection, Guid id)
    {
        await using NpgsqlCommand reading = new($"SELECT written_duration_ms FROM recording WHERE id = '{id}'", connection);

        return (long)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task<string> RestAsync(NpgsqlConnection connection, Guid id)
    {
        await using NpgsqlCommand reading = new(
            $"SELECT (to_jsonb(recording) - 'written_duration_ms')::text FROM recording WHERE id = '{id}'",
            connection);

        return (string)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task WriteAsync(NpgsqlConnection connection, Guid id, int eventId, Row row)
    {
        string outcome = row.Outcome is { } ended ? $"'{ended}'" : "NULL";
        string size = row.Outcome is null ? "NULL" : "3400000000";
        string closed = row.Outcome is null ? "NULL" : Closed;

        await using NpgsqlCommand writing = new(
            $"""
            INSERT INTO recording (
                id, reservation_id, network_id, service_id, event_id, programme_start_at,
                output_root, file_name, file_size_observed, observed_at,
                started_at_actual, stopped_at_actual, aborted_at,
                written_duration_ms, resume_count, interruptions, gaps, missed_ms,
                expected_window_start, expected_window_end, promised_window_end,
                recording_outcome, outcome_detail,
                scrambled_packets, eovf_count, measured_updated_at,
                snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres,
                snapshot_audio, snapshot_sounds, captured_at,
                broadcast_group_key, broadcast_group_role,
                cc_measured, cc_dropped_packets, cc_total_packets,
                pcr_anchor, drop_positions, pcr_reanchors, tuner_device_id, thumbnail_state)
            VALUES (
                '{id}', NULL, 32736, 1024, {eventId}, {Began},
                'bulk', '{id:N}.m2ts', {size}, {closed},
                {Began}, {closed}, {row.AbortedAt},
                {row.Written}, {row.Resumes}, '{row.Interruptions}'::jsonb, '{row.Gaps}'::jsonb, {row.MissedMs},
                {Began}, {Ended}, {Ended},
                {outcome}, '{row.Detail}'::jsonb,
                NULL, 0, NULL,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {Began},
                NULL, 'Standalone',
                false, NULL, NULL,
                NULL, '[]'::jsonb, '[]'::jsonb, 'pt3-0', 'Pending')
            """,
            connection);

        await writing.ExecuteNonQueryAsync(Cancel);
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

    private sealed record Row(long Written)
    {
        public string? Outcome { get; init; } = "Complete";

        public string AbortedAt { get; init; } = Ended;

        public string Detail { get; init; } = "[]";

        public int Resumes { get; init; }

        public string Interruptions { get; init; } = "[]";

        public string Gaps { get; init; } = "[]";

        public long MissedMs { get; init; }
    }

    private sealed record Moved(long Written, string RestBefore, string RestAfter);
}

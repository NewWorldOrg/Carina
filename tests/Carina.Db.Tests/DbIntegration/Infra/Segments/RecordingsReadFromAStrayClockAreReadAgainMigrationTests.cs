using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RecordingsReadFromAStrayClockAreReadAgainMigrationTests
{
    private const string ScratchDatabase = "carina_stray_clock_test";

    private const string BeforeTheyWereReadAgain = "20261228125828_TheLearningDataKeepsTheLinesOfTheCaptions";

    private const string Began = "timestamptz '2026-08-24 20:00:00+00'";

    private const string Ended = "timestamptz '2026-08-24 20:30:00+00'";

    private const string NoFrame = "No frame came with the first 64 pictures of the corners.";

    private const string NoStream = "Stream specifier matches no streams.";

    private const string ReadAgain = "Waiting 0 - Pending - 0 Coming - 0";

    private const string LeftAsItWas = "Failed 4 StreamMissing Ready 12 0 Made 3 0";

    private static readonly Guid Profile = new("00000000-0000-4000-a000-000000000001");

    private static readonly Guid Destination = new("00000000-0000-4000-b000-000000000001");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-ED2-006: a recording no frame of which was found where its start had been read is read again, and its captions and data broadcast are taken again")]
    public async Task ARecordingReadFromAStrayClockIsReadAgain()
        => Assert.Equal([ReadAgain], await MigratedAsync([new Row(NoFrame)]));

    [Fact(DisplayName = "BR-ED2-006: a recording that failed for another reason, or that an artefact already stands for, is left as it was")]
    public async Task ARecordingThatFailedForAnotherReasonOrHasAnArtefactIsLeftAsItWas()
        => Assert.Equal(
            [LeftAsItWas, LeftAsItWas],
            await MigratedAsync([new Row(NoStream), new Row(NoFrame) { EncodedAs = "Completed" }]));

    [Fact(DisplayName = "BR-ED2-006: an encode that failed does not keep a recording from being read again, and captions or a data broadcast it had none of stay as they are")]
    public async Task AFailedEncodeDoesNotKeepARecordingFromBeingReadAgain()
        => Assert.Equal(
            [ReadAgain, "Waiting 0 - Absent - 0 Missing - 0"],
            await MigratedAsync([new Row(NoFrame) { EncodedAs = "Failed" }, new Row(NoFrame) { WithNothingShown = true }]));

    [Fact(DisplayName = "BR-ED2-006: going back leaves the recordings waiting to be read again")]
    public async Task GoingBackLeavesThemWaiting()
        => Assert.Equal([ReadAgain], await MigratedAsync([new Row(NoFrame)], andBack: true));

    private static async Task<IReadOnlyList<string>> MigratedAsync(IReadOnlyList<Row> rows, bool andBack = false)
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheyWereReadAgain, Cancel);

        List<Guid> ids = [.. rows.Select((_, index) => new Guid($"00000000-0000-4000-9000-00000000000{index + 1}"))];

        await using (NpgsqlConnection writing = await OpenAsync())
        {
            await RunAsync(
                writing,
                $"""
                INSERT INTO encode_profile (id, label, codec, resolution, deinterlace, rate_factor, quantiser, defined_at)
                VALUES ('{Profile}', 'Viewing', 'H264', 'AsSource', 'Leave', 23, 24, {Began});
                INSERT INTO encode_destination (id, label, output_root, default_profile_id, defined_at)
                VALUES ('{Destination}', 'Shelf', 'encodes', '{Profile}', {Began});
                """);

            foreach ((Row row, int index) in rows.Select((row, index) => (row, index)))
            {
                await RunAsync(writing, Written(ids[index], 4001 + index, row));
            }
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        if (andBack)
        {
            await migrator.MigrateAsync(BeforeTheyWereReadAgain, Cancel);
        }

        List<string> standing = [];

        await using (NpgsqlConnection reading = await OpenAsync())
        {
            foreach (Guid id in ids)
            {
                standing.Add(await StandingAsync(reading, id));
            }
        }

        await context.Database.EnsureDeletedAsync(Cancel);

        return standing;
    }

    private static string Written(Guid id, int eventId, Row row)
    {
        string captions = row.WithNothingShown ? $"'Absent', {Ended}, NULL" : $"'Ready', {Ended}, 12";
        string broadcast = row.WithNothingShown ? $"'Missing', {Ended}, NULL" : $"'Made', {Ended}, 3";
        string encoded = row.EncodedAs is not { } status
            ? string.Empty
            : $"""
               INSERT INTO encode_job (
                   id, recording_id, profile_id, destination_id, output_root, status, attempt, queued_at, started_at, ended_at,
                   artefact_name, failure, failure_note, failure_noticed_at)
               VALUES (
                   gen_random_uuid(), '{id}', '{Profile}', '{Destination}', 'encodes', '{status}', 1, {Ended}, {Ended}, {Ended},
                   '{id:N}.{Profile:N}.mp4', {(status is "Failed" ? $"'HeadTooFar', 'too far', {Ended}" : "NULL, NULL, NULL")});
               """;

        return $"""
            INSERT INTO recording (
                id, network_id, service_id, event_id, programme_start_at, output_root, file_name, file_size_observed, observed_at,
                started_at_actual, stopped_at_actual, aborted_at, written_duration_ms, resume_count, interruptions, gaps, missed_ms,
                expected_window_start, expected_window_end, promised_window_end, recording_outcome, outcome_detail,
                eovf_count, snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres, snapshot_audio, snapshot_sounds,
                captured_at, broadcast_group_role, cc_measured, drop_positions, pcr_reanchors, tuner_device_id, thumbnail_state,
                caption_state, captions_made_at, caption_pictures, data_broadcast_state, data_broadcast_made_at, data_broadcast_modules)
            VALUES (
                '{id}', 32736, 1024, {eventId}, {Began}, 'bulk', '{id:N}.m2ts', 3400000000, {Ended},
                {Began}, {Ended}, {Ended}, 1800000, 0, '[]'::jsonb, '[]'::jsonb, 0,
                {Began}, {Ended}, {Ended}, 'Complete', '[]'::jsonb,
                0, 'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0,
                {Began}, 'Standalone', false, '[]'::jsonb, '[]'::jsonb, 'tuner-0', 'Pending',
                {captions}, {broadcast});
            INSERT INTO segment_extraction (
                recording_id, state, read_through, gaps, failures, failure, failure_reason, version_number, version_origin,
                created_at, updated_at, audio, genres, marks, name, network_id, service_id, programme_starts_at, programme_ends_at,
                recording_started_at)
            VALUES (
                '{id}', 'Failed', interval '0', '[]'::jsonb, 4, 'StreamMissing', '{row.Reason}', 2, 'RecordingFile',
                {Ended}, {Ended}, 'Stereo', '[]'::jsonb, '[]'::jsonb, 'A programme', 32736, 1024, {Began}, {Ended},
                {Began});
            {encoded}
            """;
    }

    private static async Task<string> StandingAsync(NpgsqlConnection connection, Guid id)
    {
        await using NpgsqlCommand reading = new(
            $"""
            SELECT concat_ws(' ', state, failures, coalesce(failure, '-'),
                             caption_state, coalesce(caption_pictures::text, '-'), caption_attempts,
                             data_broadcast_state, coalesce(data_broadcast_modules::text, '-'), data_broadcast_attempts)
            FROM recording JOIN segment_extraction ON recording_id = id
            WHERE id = '{id}'
            """,
            connection);

        return (string)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand running = new(sql, connection);

        await running.ExecuteNonQueryAsync(Cancel);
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

    private sealed record Row(string Reason)
    {
        public string? EncodedAs { get; init; }

        public bool WithNothingShown { get; init; }
    }
}

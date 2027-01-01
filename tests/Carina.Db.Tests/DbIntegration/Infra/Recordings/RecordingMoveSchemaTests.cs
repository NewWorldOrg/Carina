using System.Globalization;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Recordings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RecordingMoveSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>, IAsyncLifetime
{
    private const string Airs = "timestamptz '2026-08-24 20:00:00+00'";

    private const string Ends = "timestamptz '2026-08-24 21:00:00+00'";

    private const string WhyItWasCutShort =
        """[{"fault": "ShortOfTheWindow", "tuneFailure": null, "note": "", "noticedAt": "2026-08-24T21:00:00Z"}]""";

    private static readonly Guid Recording = Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001");

    public async Task InitializeAsync()
    {
        await RunAsync("TRUNCATE recording CASCADE");
        await RunAsync(
            $$"""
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
                '{{Recording}}', NULL, 47101, 1024, 4101, {{Airs}},
                'primary', '{{Recording:N}}.ts', 1000, {{Ends}},
                {{Airs}}, {{Ends}}, {{Ends}},
                0, 0, '[]'::jsonb,
                {{Airs}}, {{Ends}}, {{Ends}},
                'Truncated', '{{WhyItWasCutShort}}'::jsonb,
                0, 0, NULL,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {{Airs}},
                NULL, 'Standalone',
                false, NULL, NULL,
                NULL, '[]'::jsonb, '[]'::jsonb, 'made-up-0', 'Pending')
            """);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact(DisplayName = "the table of moves keeps the recording, the two disks, the step, why it failed, its size and the two times")]
    public async Task TheColumnsAreTheOnesTheDesignNames()
        => Assert.Equal(
            "recording_id uuid NOT NULL, "
            + "from_disk character varying(64) NOT NULL, "
            + "to_disk character varying(64) NOT NULL, "
            + "step character varying(16) NOT NULL, "
            + "reason character varying(64) NULL, "
            + "bytes bigint NULL, "
            + "asked_at timestamp with time zone NOT NULL, "
            + "changed_at timestamp with time zone NOT NULL",
            await ScalarAsync(
                """
                SELECT string_agg(
                    column_name || ' ' || data_type
                    || coalesce('(' || character_maximum_length || ')', '')
                    || CASE is_nullable WHEN 'YES' THEN ' NULL' ELSE ' NOT NULL' END
                    || coalesce(' DEFAULT ' || column_default, ''),
                    ', ' ORDER BY ordinal_position)
                FROM information_schema.columns
                WHERE table_name = 'recording_move'
                """));

    [Fact(DisplayName = "a recording has one move at most, and the row of a move goes when its recording goes")]
    public async Task ARecordingHasOneMoveAndTakesItAlong()
    {
        Assert.Equal(
            "CREATE UNIQUE INDEX pk_recording_move ON public.recording_move USING btree (recording_id)",
            await ScalarAsync(
                "SELECT string_agg(indexdef, '; ' ORDER BY indexname) FROM pg_indexes WHERE tablename = 'recording_move'"));
        Assert.Equal(
            "FOREIGN KEY (recording_id) REFERENCES recording(id) ON DELETE CASCADE",
            await ScalarAsync(
                """
                SELECT string_agg(pg_get_constraintdef(oid), '; ') FROM pg_constraint
                WHERE contype = 'f' AND 'recording_move'::regclass IN (conrelid, confrelid)
                """));

        await AskAsync("'shelf-a'", "'waiting'");
        await RunAsync($"DELETE FROM recording WHERE id = '{Recording}'");

        Assert.Equal("0", await ScalarAsync("SELECT count(*) FROM recording_move"));
    }

    [Fact(DisplayName = "no move is kept for a recording the ledger does not hold")]
    public async Task AMoveNeedsItsRecording()
    {
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync(
                $"""
                INSERT INTO recording_move (recording_id, from_disk, to_disk, step, asked_at, changed_at)
                VALUES ('{Guid.NewGuid()}', 'primary', 'shelf-a', 'waiting', now(), now())
                """));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
    }

    [Theory(DisplayName = "a move is at one of the five steps the design names")]
    [InlineData("waiting")]
    [InlineData("copying")]
    [InlineData("switched")]
    [InlineData("done")]
    [InlineData("failed")]
    public async Task AMoveIsAtOneOfTheFiveSteps(string step)
    {
        await AskAsync("'shelf-a'", $"'{step}'");

        Assert.Equal(step, await ScalarAsync("SELECT step FROM recording_move"));
    }

    [Theory(DisplayName = "the table refuses a step the design does not name")]
    [InlineData("'moving'")]
    [InlineData("'Waiting'")]
    [InlineData("''")]
    public async Task AnyOtherStepIsRefused(string step)
    {
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => AskAsync("'shelf-a'", step));

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, "ck_recording_move_step"),
            (refused.SqlState, refused.ConstraintName));
    }

    [Fact(DisplayName = "the table refuses a move to the disk the recording leaves")]
    public async Task AMoveGoesToAnotherDisk()
    {
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => AskAsync("'primary'", "'waiting'"));

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, "ck_recording_move_disks"),
            (refused.SqlState, refused.ConstraintName));
    }

    private Task AskAsync(string to, string step)
        => RunAsync(
            $"""
            INSERT INTO recording_move (recording_id, from_disk, to_disk, step, asked_at, changed_at)
            VALUES ('{Recording}', 'primary', {to}, {step}, now(), now())
            """);

    private async Task RunAsync(string sql)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);

        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> ScalarAsync(string query)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(query, connection);

        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}

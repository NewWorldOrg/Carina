using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Recordings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheGuardsOfARecordingSearchTheSchemaTheyLiveInMigrationTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    private const string Airs = "timestamptz '2026-08-24 20:00:00+00'";

    private const string Ends = "timestamptz '2026-08-24 21:00:00+00'";

    private const string Now = "timestamptz '2026-08-24 12:00:00+00'";

    private const string OneBreak = """
        '[{"fault":"DriverLost","occurredAt":"2026-08-24T20:10:00Z","resumedAt":"2026-08-24T20:11:00Z"}]'::jsonb
        """;

    private const string OneReason = """
        '[{"fault":"DriverLost","tuneFailure":null,"note":"","noticedAt":"2026-08-24T20:10:00Z"}]'::jsonb
        """;

    private const string TwoBuckets = """
        '[{"second":12,"continuity":3,"scrambled":0},{"second":40,"continuity":0,"scrambled":188}]'::jsonb
        """;

    private const string OneReanchor = """
        '[{"second":20,"before":8589934591,"after":0}]'::jsonb
        """;

    [Fact]
    public async Task ACallerThatSearchesNoSchemaWritesARecordingWhoseEveryListIsFilled()
    {
        await using NpgsqlConnection connection = await SearchingNoSchemaAsync();

        Guid recording = await Record(connection, 47001, null);

        Assert.Equal(1L, await Scalar(connection, $"SELECT count(*) FROM public.recording WHERE id = '{recording}'"));
    }

    [Fact]
    public async Task ACallerThatSearchesNoSchemaSettlesARecordingAndTheReservationHearsOfIt()
    {
        await using NpgsqlConnection connection = await SearchingNoSchemaAsync();
        Guid reservation = await Reserve(connection, 47011);
        Guid recording = await Record(connection, 47011, reservation);

        await Execute(
            connection,
            $"""
            UPDATE public.recording
            SET recording_outcome = 'Truncated', stopped_at_actual = {Ends}, observed_at = {Ends},
                aborted_at = {Ends}, file_size_observed = 1200000, outcome_detail = {OneReason}
            WHERE id = '{recording}'
            """);

        Assert.Equal(
            "Truncated",
            await Scalar(connection, $"SELECT recording_outcome FROM public.reservation WHERE id = '{reservation}'"));
    }

    private async Task<NpgsqlConnection> SearchingNoSchemaAsync()
    {
        NpgsqlConnection connection = await database.OpenAsync();
        await Execute(connection, "SELECT pg_catalog.set_config('search_path', '', false)");

        return connection;
    }

    private static async Task<Guid> Reserve(NpgsqlConnection connection, int networkId)
    {
        var id = Guid.NewGuid();

        await Execute(
            connection,
            $"""
            INSERT INTO public.reservation (
                id, network_id, service_id, event_id, programme_start_at, rule_id, priority,
                start_at, end_at, end_at_confirmed, margin_before, margin_after,
                snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres,
                snapshot_audio, snapshot_sounds, captured_at,
                epg_diverged, epg_diverged_detail, epg_missing, acknowledged_at,
                broadcast_group_key, broadcast_group_role, state, started_at, recording_outcome, created_at)
            VALUES (
                '{id}', {networkId}, 1024, 4001, {Airs}, NULL, 10,
                {Airs}, {Ends}, true, 0, 0,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {Now},
                false, '[]'::jsonb, false, NULL,
                NULL, 'Standalone', 'Scheduled', {Airs}, NULL, {Now})
            """);

        return id;
    }

    private static async Task<Guid> Record(NpgsqlConnection connection, int networkId, Guid? reservationId)
    {
        var id = Guid.NewGuid();

        await Execute(
            connection,
            $"""
            INSERT INTO public.recording (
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
                '{id}', {(reservationId is { } held ? $"'{held}'" : "NULL")},
                {networkId}, 1024, 4001, {Airs},
                'bulk', '{id:N}.m2ts', NULL, NULL,
                {Airs}, NULL, NULL,
                0, 1, {OneBreak},
                {Airs}, {Ends}, {Ends},
                NULL, '[]'::jsonb,
                188, 0, {Airs},
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {Now},
                NULL, 'Standalone',
                true, 3, 1000,
                900000, {TwoBuckets}, {OneReanchor}, 'pt3-0', 'Pending')
            """);

        return id;
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> Scalar(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        object? read = await command.ExecuteScalarAsync();

        return read is DBNull ? null : read;
    }
}

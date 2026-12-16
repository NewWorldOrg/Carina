using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Reservations;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class ReservationsSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    private const string Airs = "timestamptz '2026-08-24 20:00:00+00'";

    private const string TuneFailed = "'[\"TuneFailed\"]'::jsonb";

    private const string Ends = "timestamptz '2026-08-24 21:00:00+00'";

    private const string Now = "timestamptz '2026-08-24 12:00:00+00'";

    private const string Claimed = "timestamptz '2026-08-24 19:59:00+00'";

    private static readonly DateTime NowAsAnInstant = new(2026, 8, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task TheDatabaseRefusesASecondReservationForTheSameProgramme()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await Reserve(connection, 70001, 4001, Airs);

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70001, 4001, Airs));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, refusal.SqlState);
        Assert.Equal("ux_reservation_programme", refusal.ConstraintName);
    }

    [Fact]
    public async Task TheSameEventIdAtAnotherStartIsAnotherProgramme()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await Reserve(connection, 70002, 4001, Airs);
        await Reserve(connection, 70002, 4001, $"{Airs} + interval '7 days'");

        Assert.Equal(2, await Count(connection, "reservation WHERE network_id = 70002"));
    }

    [Fact]
    public async Task ACancelledReservationGoesOnHoldingItsProgrammeDown()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await Reserve(connection, 70003, 4001, Airs, state: "Cancelled");

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70003, 4001, Airs));

        Assert.Equal("ux_reservation_programme", refusal.ConstraintName);
    }

    [Fact]
    public async Task TheDatabaseKnowsOnlyTheFourStatesThisDomainOwns()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        foreach ((int order, string owned) in new[] { "Scheduled", "Conflict", "Cancelled", "Missed" }.Index())
        {
            await Reserve(connection, 70004, 4001 + order, Airs, state: owned);
        }

        foreach ((int order, string borrowed) in new[] { "Recording", "Complete", "Failed" }.Index())
        {
            PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
                () => Reserve(connection, 70004, 4900 + order, Airs, state: borrowed));

            Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);
            Assert.Equal("ck_reservation_state", refusal.ConstraintName);
        }
    }

    [Fact]
    public async Task AnOutcomeWithoutAClaimIsRefused()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70005, 4001, Airs, recordingOutcome: "'Failed'"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.Equal("ck_reservation_recording_outcome", refusal.ConstraintName);
    }

    [Fact]
    public async Task TheCompositeStateIsReadFromWhatRecordingWrote()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await Reserve(connection, 70006, 4001, Airs);
        await Reserve(connection, 70006, 4002, Airs, startedAt: Now);
        await Reserve(connection, 70006, 4003, Airs, startedAt: Now, recordingOutcome: "'Truncated'");
        await Reserve(connection, 70006, 4004, Airs, state: "Conflict");

        Assert.Equal("Scheduled", await Composite(connection, 70006, 4001));
        Assert.Equal("Recording", await Composite(connection, 70006, 4002));
        Assert.Equal("Truncated", await Composite(connection, 70006, 4003));
        Assert.Equal("Conflict", await Composite(connection, 70006, 4004));
    }

    [Fact]
    public async Task AReservationSurvivesTheProgrammeGuideBeingThrownAway()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await Programme(connection, 70007, 4001);
        await Reserve(connection, 70007, 4001, Airs);

        await Execute(connection, "TRUNCATE broadcast_service, programme CASCADE");

        Assert.Equal(0, await Count(connection, "programme"));
        Assert.Equal(
            "A programme",
            await Scalar(
                connection,
                "SELECT snapshot_name FROM reservation WHERE network_id = 70007 AND event_id = 4001"));
    }

    [Fact]
    public async Task ASoundTheSystemHasNoWordForNeverLandsOnAReservation()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid reserved = await Reserve(connection, 70020, 4001, Airs);

        PostgresException named = await Assert.ThrowsAsync<PostgresException>(
            () => Execute(
                connection,
                $"UPDATE reservation SET snapshot_audio = 'Quadraphonic' WHERE id = '{reserved}'"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, named.SqlState);
        Assert.Equal("ck_reservation_snapshot_audio", named.ConstraintName);

        PostgresException counted = await Assert.ThrowsAsync<PostgresException>(
            () => Execute(connection, $"UPDATE reservation SET snapshot_sounds = -1 WHERE id = '{reserved}'"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, counted.SqlState);
        Assert.Equal("ck_reservation_snapshot_sounds", counted.ConstraintName);
    }

    [Fact]
    public async Task DeletingARuleAReservationStillPointsAtIsRefusedByTheDatabaseItself()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid rule = await Rule(connection);
        await Reserve(connection, 70008, 4001, Airs, ruleId: rule);

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Execute(connection, $"DELETE FROM rule WHERE id = '{rule}'"));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refusal.SqlState);
        Assert.Equal("fk_reservation_rule_rule_id", refusal.ConstraintName);
        Assert.Equal(1, await Count(connection, $"rule WHERE id = '{rule}'"));
        Assert.Equal(
            rule,
            await Scalar(connection, "SELECT rule_id FROM reservation WHERE network_id = 70008 AND event_id = 4001"));
    }

    [Fact]
    public async Task ARuleGoesOnceWhatItMadeHasBeenLetGoOfIt()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid rule = await Rule(connection);
        await Reserve(connection, 70015, 4001, Airs, ruleId: rule);

        await Execute(connection, $"UPDATE reservation SET rule_id = NULL WHERE rule_id = '{rule}'");
        await Execute(connection, $"DELETE FROM rule WHERE id = '{rule}'");

        Assert.Equal(0, await Count(connection, $"rule WHERE id = '{rule}'"));
        Assert.Equal(1, await Count(connection, "reservation WHERE network_id = 70015"));
    }

    [Fact]
    public async Task TheLedgerIsNotDraggedAwayWithTheReservation()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid reservation = await Reserve(connection, 70009, 4001, Airs);
        await Record(connection, reservation, "Competing");

        await Execute(connection, $"DELETE FROM reservation WHERE id = '{reservation}'");

        Assert.Equal(1, await Count(connection, $"reservation_outcome WHERE reservation_id = '{reservation}'"));
    }

    [Fact]
    public async Task ALedgerEntryIsNotFlattenedIntoOneString()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid reservation = await Reserve(connection, 70010, 4001, Airs);

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Record(connection, reservation, "TuneFailure", faults: TuneFailed));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.Equal("ck_reservation_outcome_tune_failure", refusal.ConstraintName);

        await Record(
            connection,
            reservation,
            "TuneFailure",
            tuneFailure: "'IncompletePsi'",
            faults: TuneFailed);
    }

    [Fact]
    public async Task AnAcknowledgementWithoutADivergenceIsRefused()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70011, 4001, Airs, acknowledgedAt: Now));

        Assert.Equal("ck_reservation_divergence", refusal.ConstraintName);
    }

    [Fact]
    public async Task AReservationWithNowhereToTuneKeepsItsStateAndCarriesAMark()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid marked = await Reserve(connection, 70012, 4001, Airs, receptionUnavailableSince: Now);

        Assert.Equal(
            "Scheduled",
            await Scalar(connection, $"SELECT state FROM reservation WHERE id = '{marked}'"));
        Assert.Equal(
            true,
            await Scalar(connection, $"SELECT reception_unavailable FROM reservation WHERE id = '{marked}'"));
        Assert.Equal("Scheduled", await Composite(connection, 70012, 4001));
    }

    [Fact]
    public async Task AMarkWithoutTheMomentItWasNoticedIsRefused()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70013, 4001, Airs, receptionUnavailable: true));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.Equal("ck_reservation_reception", refusal.ConstraintName);
    }

    [Fact]
    public async Task TheMomentWithoutTheMarkIsRefusedJustAsTheMarkWithoutTheMomentIs()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(
                connection,
                70014,
                4001,
                Airs,
                receptionUnavailable: false,
                receptionUnavailableSince: Now));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.Equal("ck_reservation_reception", refusal.ConstraintName);
    }

    [Fact]
    public async Task TheClaimableIndexNarrowsToWhatRecordingMayStart()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        string definition = (string)(await Scalar(
            connection,
            "SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_reservation_claimable'"))!;

        Assert.Contains("started_at IS NULL", definition, StringComparison.Ordinal);
        Assert.Contains("'Scheduled'", definition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoTableOutsideThisDomainIsTiedToAReservation()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        long reaching = (long)(await Scalar(
            connection,
            """
            SELECT count(*)
            FROM pg_constraint AS c
            JOIN pg_class AS child ON child.oid = c.conrelid
            JOIN pg_class AS parent ON parent.oid = c.confrelid
            WHERE c.contype = 'f'
              AND (
                    (child.relname IN ('reservation', 'rule', 'reservation_outcome')
                     AND parent.relname NOT IN ('reservation', 'rule', 'reservation_outcome'))
                 OR (parent.relname IN ('reservation', 'rule', 'reservation_outcome')
                     AND child.relname NOT IN ('reservation', 'rule', 'reservation_outcome'))
                  )
            """))!;

        Assert.Equal(0, reaching);
    }

    [Fact]
    public async Task ACancelledReservationOnTheShelfSaysWhyItWasCancelled()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70011, 4001, Airs, state: "Cancelled", cancelledBecause: "NULL"));

        Assert.Equal("ck_reservation_cancellation", refusal.ConstraintName);
    }

    [Fact]
    public async Task AReservationStillInTheRunningCarriesNoReasonForBeingCancelled()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70012, 4001, Airs, cancelledBecause: "'ByHand'"));

        Assert.Equal("ck_reservation_cancellation", refusal.ConstraintName);
    }

    [Fact]
    public async Task TheDatabaseKnowsOnlyTheTwoReasonsAReservationIsTakenOutOfTheRunning()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        foreach ((int order, string owned) in new[] { "ByHand", "ProgrammeGone" }.Index())
        {
            await Reserve(
                connection,
                70013,
                4001 + order,
                Airs,
                state: "Cancelled",
                cancelledBecause: $"'{owned}'");
        }

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Reserve(connection, 70013, 4003, Airs, state: "Cancelled", cancelledBecause: "'Whenever'"));

        Assert.Equal("ck_reservation_cancellation", refusal.ConstraintName);
        Assert.Equal(2, await Count(connection, "reservation WHERE network_id = 70013"));
    }

    [Fact]
    public async Task TheStoredCompositeAndTheEntityGiveTheSameAnswerForEveryCombinationTheTableHolds()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        var disagreed = new List<string>();
        int eventId = 5000;

        foreach ((ReservationState state, DateTime? startedAt, RecordingOutcome? outcome) in Combinations())
        {
            await ReserveCombination(connection, eventId, state, startedAt, outcome);

            string stored = await CompositeOfCombination(connection, eventId);
            string entity = Rehydrated(state, startedAt, outcome).Standing.ToString();

            if (!string.Equals(stored, entity, StringComparison.Ordinal))
            {
                disagreed.Add(
                    $"state={state}, claimed={startedAt is not null}, outcome={outcome?.ToString() ?? "none"}: "
                    + $"the column says {stored} and the entity says {entity}");
            }

            eventId++;
        }

        Assert.Empty(disagreed);
        Assert.Equal(20, eventId - 5000);
    }

    [Fact(DisplayName = "what a reservation asks about encoding reaches the recorder, because the recording copies it as it begins")]
    public async Task WhatAReservationAsksReachesTheRecorder()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        Assert.Equal(
            1L,
            await Scalar(
                connection,
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_name = 'reservation_recording_tick' AND column_name = 'encode_when_recorded'
                """));
    }

    [Fact(DisplayName = "a row written without saying anything about encoding asks for one, which is what every row did before one could say otherwise")]
    public async Task ARowThatSaysNothingAsksForAnEncode()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        Assert.Equal(
            "true",
            await Scalar(
                connection,
                """
                SELECT column_default FROM information_schema.columns
                WHERE table_name = 'reservation' AND column_name = 'encode_when_recorded'
                """));

        Assert.Equal(
            "NO",
            await Scalar(
                connection,
                """
                SELECT is_nullable FROM information_schema.columns
                WHERE table_name = 'reservation' AND column_name = 'encode_when_recorded'
                """));
    }

    [Theory]
    [InlineData(70031, "Scheduled", null, "ended_without = 'Missed', ended_without_at = now()")]
    [InlineData(70032, "Missed", null, "ended_without = 'Missed'")]
    [InlineData(70033, "Missed", null, "ended_without_at = now()")]
    [InlineData(70034, "Missed", null, "ended_without = 'TuneFailure', ended_without_at = now()")]
    [InlineData(70035, "Missed", null, "ended_without = 'Lost', ended_without_at = now()")]
    [InlineData(
        70036,
        "Missed",
        null,
        "ended_without = 'Missed', ended_without_at = now(), ended_without_recorded_instead = gen_random_uuid(), "
        + "ended_without_recorded_instead_title = 'A programme'")]
    [InlineData(
        70037,
        "Missed",
        null,
        "ended_without = 'Competing', ended_without_at = now(), ended_without_recorded_instead = gen_random_uuid()")]
    [InlineData(
        70038,
        "Missed",
        null,
        "ended_without = 'TuneFailure', ended_without_tune_failure = 'NoLock', "
        + "ended_without_gave_up_because = 'AttemptsSpent', ended_without_at = now()")]
    [InlineData(
        70039,
        "Missed",
        null,
        "ended_without = 'RecordingFailure', ended_without_gave_up_because = 'NotTransient', ended_without_at = now()")]
    [InlineData(70040, "Missed", null, "ended_without_tune_failure = 'NoLock'")]
    [InlineData(70041, "Scheduled", "'Complete'", "ended_without = 'RecordingFailure', ended_without_at = now()")]
    [InlineData(70042, "Scheduled", "'Failed'", "ended_without = 'Missed', ended_without_at = now()")]
    public async Task Fr2AnEndingTheReservationCannotHaveIsRefusedByTheDatabaseItself(
        int networkId,
        string state,
        string? recordingOutcome,
        string ending)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid id = await Reserve(
            connection,
            networkId,
            4001,
            Airs,
            state,
            startedAt: recordingOutcome is null ? null : Claimed,
            recordingOutcome: recordingOutcome);

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => Execute(connection, $"UPDATE reservation SET {ending} WHERE id = '{id}'"));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.Equal("ck_reservation_ended_without", refusal.ConstraintName);
    }

    [Theory]
    [InlineData(
        70051,
        "Missed",
        null,
        "ended_without = 'Competing', ended_without_at = now(), ended_without_recorded_instead = gen_random_uuid(), "
        + "ended_without_recorded_instead_title = 'A programme'")]
    [InlineData(
        70052,
        "Missed",
        null,
        "ended_without = 'TuneFailure', ended_without_tune_failure = 'StreamMismatch', "
        + "ended_without_gave_up_because = 'NotTransient', ended_without_at = now()")]
    [InlineData(
        70053,
        "Missed",
        null,
        "ended_without = 'RecordingFailure', ended_without_gave_up_because = 'BroadcastOver', ended_without_at = now()")]
    [InlineData(70054, "Scheduled", "'Failed'", "ended_without = 'RecordingFailure', ended_without_at = now()")]
    public async Task Fr2AnEndingTheReservationCanHaveIsKept(
        int networkId,
        string state,
        string? recordingOutcome,
        string ending)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        Guid id = await Reserve(
            connection,
            networkId,
            4001,
            Airs,
            state,
            startedAt: recordingOutcome is null ? null : Claimed,
            recordingOutcome: recordingOutcome);

        await Execute(connection, $"UPDATE reservation SET {ending} WHERE id = '{id}'");

        Assert.NotNull(await Scalar(connection, $"SELECT ended_without FROM reservation WHERE id = '{id}'"));
    }

    private static string Because(string state, string? cancelledBecause)
        => cancelledBecause ?? (state is "Cancelled" ? "'ByHand'" : "NULL");

    private static async Task<Guid> Reserve(
        NpgsqlConnection connection,
        int networkId,
        int eventId,
        string programmeStartAt,
        string state = "Scheduled",
        string? startedAt = null,
        string? recordingOutcome = null,
        string? acknowledgedAt = null,
        Guid? ruleId = null,
        bool? receptionUnavailable = null,
        string? receptionUnavailableSince = null,
        string? cancelledBecause = null)
    {
        var id = Guid.NewGuid();

        await Execute(
            connection,
            $"""
            INSERT INTO reservation (
                id, network_id, service_id, event_id, programme_start_at, rule_id, priority,
                start_at, end_at, end_at_confirmed, margin_before, margin_after,
                snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres,
                snapshot_audio, snapshot_sounds, captured_at,
                epg_diverged, epg_diverged_detail, epg_missing, acknowledged_at,
                reception_unavailable, reception_unavailable_since,
                broadcast_group_key, broadcast_group_role, state, cancelled_because,
                started_at, recording_outcome, created_at)
            VALUES (
                '{id}', {networkId}, 1024, {eventId}, {programmeStartAt},
                {(ruleId is { } rule ? $"'{rule}'" : "NULL")}, 10,
                {Airs}, {Ends}, true, 10, 30,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {Now},
                false, '[]'::jsonb, false, {acknowledgedAt ?? "NULL"},
                {(receptionUnavailable ?? receptionUnavailableSince is not null).ToString().ToLowerInvariant()},
                {receptionUnavailableSince ?? "NULL"},
                NULL, 'Standalone', '{state}',
                {Because(state, cancelledBecause)},
                {startedAt ?? "NULL"}, {recordingOutcome ?? "NULL"}, {Now})
            """);

        return id;
    }

    private static async Task<Guid> Rule(NpgsqlConnection connection)
    {
        var id = Guid.NewGuid();

        await Execute(
            connection,
            $"""
            INSERT INTO rule (id, name, query, priority, enabled, margin_before, margin_after, created_at)
            VALUES ('{id}', 'Drama', 'keyword=drama', 10, true, 10, 30, {Now})
            """);

        return id;
    }

    private static Task Record(
        NpgsqlConnection connection,
        Guid reservationId,
        string kind,
        string? tuneFailure = null,
        string? recordingOutcome = null,
        string? faults = null)
        => Execute(
            connection,
            $"""
            INSERT INTO reservation_outcome (
                id, reservation_id, network_id, service_id, event_id, programme_start_at, snapshot_name,
                effective_start_at, effective_end_at, priority, rule_id, kind, tune_failure,
                recording_outcome, faults, recorded_instead, occurred_at)
            VALUES (
                '{Guid.NewGuid()}', '{reservationId}', 70001, 1024, 4001, {Airs}, 'A programme',
                {Airs}, {Ends}, 10, NULL, '{kind}', {tuneFailure ?? "NULL"},
                {recordingOutcome ?? "NULL"}, {faults ?? "'[]'::jsonb"}, '[]'::jsonb, {Now})
            """);

    private static Task Programme(NpgsqlConnection connection, int networkId, int eventId)
        => Execute(
            connection,
            $"""
            INSERT INTO programme (
                network_id, service_id, event_id, transport_stream_id, start_at, end_at,
                name, summary, is_shadow, genres, items, related, has_subtitles, audio, sounds,
                video, aspect, running, source, updated_at)
            VALUES (
                {networkId}, 1024, {eventId}, 32736, {Airs}, {Ends},
                'A programme', 'What it is about', false, '[]'::jsonb, '[]'::jsonb, '[]'::jsonb,
                false, 'Undetermined', 0, 'Undetermined', 'Undetermined', 'Undetermined', 'ScheduleBasic', {Now})
            """);

    private static async Task<string?> Composite(NpgsqlConnection connection, int networkId, int eventId)
        => await Scalar(
            connection,
            $"SELECT composite_state FROM reservation WHERE network_id = {networkId} AND event_id = {eventId}") as string;

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> Count(NpgsqlConnection connection, string from)
        => (long)(await Scalar(connection, $"SELECT count(*) FROM {from}"))!;

    private static async Task<object?> Scalar(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        object? read = await command.ExecuteScalarAsync();

        return read is DBNull ? null : read;
    }

    private static IEnumerable<(ReservationState, DateTime?, RecordingOutcome?)> Combinations()
    {
        foreach (ReservationState state in Enum.GetValues<ReservationState>())
        {
            yield return (state, null, null);
            yield return (state, NowAsAnInstant, null);

            foreach (RecordingOutcome outcome in Enum.GetValues<RecordingOutcome>())
            {
                yield return (state, NowAsAnInstant, outcome);
            }
        }
    }

    private static Reservation Rehydrated(
        ReservationState state,
        DateTime? startedAt,
        RecordingOutcome? outcome)
        => Reservation.Rehydrate(
            ReservationId.New(),
            new ProgrammeRef(new NetworkId(60100), new ServiceId(1024), new EventId(4001), NowAsAnInstant.AddHours(8)),
            null,
            new Priority(10),
            NowAsAnInstant.AddHours(8),
            NowAsAnInstant.AddHours(9),
            true,
            Margin.OfSeconds(10),
            Margin.OfSeconds(30),
            new ProgrammeSnapshot(
                "A programme",
                "What it is about",
                string.Empty,
                [],
                NowAsAnInstant,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            state,
            startedAt,
            outcome,
            false,
            [],
            false,
            null,
            false,
            null,
            NowAsAnInstant,
            state is ReservationState.Cancelled ? ReservationCancellation.ByHand : null);

    private static async Task ReserveCombination(
        NpgsqlConnection connection,
        int eventId,
        ReservationState state,
        DateTime? startedAt,
        RecordingOutcome? outcome)
    {
        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO reservation (
                id, network_id, service_id, event_id, programme_start_at, rule_id, priority,
                start_at, end_at, end_at_confirmed, margin_before, margin_after,
                snapshot_name, snapshot_summary, snapshot_extended, snapshot_genres,
                snapshot_audio, snapshot_sounds, captured_at,
                epg_diverged, epg_diverged_detail, epg_missing, acknowledged_at,
                reception_unavailable, reception_unavailable_since,
                broadcast_group_key, broadcast_group_role, state, cancelled_because,
                started_at, recording_outcome, created_at)
            VALUES (
                '{Guid.NewGuid()}', 60100, 1024, {eventId}, {Airs}, NULL, 10,
                {Airs}, {Ends}, true, 10, 30,
                'A programme', 'What it is about', '', '[]'::jsonb, 'Undetermined', 0, {Airs},
                false, '[]'::jsonb, false, NULL, false, NULL,
                NULL, 'Standalone', '{state}',
                {(state is ReservationState.Cancelled ? "'ByHand'" : "NULL")},
                {(startedAt is null ? "NULL" : Claimed)},
                {(outcome is null ? "NULL" : $"'{outcome}'")}, {Airs})
            """;

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> CompositeOfCombination(NpgsqlConnection connection, int eventId)
    {
        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText =
            $"SELECT composite_state FROM reservation WHERE network_id = 60100 AND event_id = {eventId}";

        return (string)(await command.ExecuteScalarAsync())!;
    }
}

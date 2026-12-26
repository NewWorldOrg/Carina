using System.Globalization;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class LearningAnswersOnlyTheOpeningsAndEndingsTheRulesLeaveOpenMigrationTests
{
    private const string ScratchDatabase = "carina_learning_answers_themes_test";

    private const string BeforeTheNewLearning = "20261222085121_ADetectionSaysWhichRulesDecidedItAndWhereItsProgrammeStarted";

    private const string TheNewLearning = "20261223031844_LearningAnswersOnlyTheOpeningsAndEndingsTheRulesLeaveOpen";

    private const string Weights = """{"classes": {"Break": {"bias": -2.5, "features": {"logoShare": -3.0}}}}""";

    private const string Scales = """{"logoShare": {"mean": 0, "sd": 1}}""";

    private const string Profile = "4d5e6f70-8192-4a3b-b4c5-d6e7f8091a2b";

    private const string Destination = "5e6f7081-92a3-4b4c-85d6-e7f8091a2b3c";

    private const string Versions =
        """
        SELECT string_agg(
            concat_ws(' ', number, CASE WHEN made_at > now() - interval '10 minutes' THEN 'now' ELSE to_char(made_at AT TIME ZONE 'UTC', 'MM-DD') END, coalesce(model::text, 'NULL')),
            ', ' ORDER BY number)
        FROM segment_model_version
        """;

    private const string Detections = "SELECT string_agg(to_jsonb(detection)::text, ' ' ORDER BY recording_id) FROM segment_detection AS detection";

    private const string Schema =
        """
        SELECT array_agg(described ORDER BY described) FROM (
            SELECT concat_ws(' ', 'column', table_name, column_name, data_type, character_maximum_length, numeric_precision, 'nullable', is_nullable, 'default', coalesce(column_default, 'none'), is_identity, is_generated)
            FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL
            SELECT concat_ws(' ', 'constraint', conrelid::regclass, conname, contype, convalidated, pg_get_constraintdef(oid))
            FROM pg_constraint WHERE connamespace = 'public'::regnamespace
            UNION ALL
            SELECT concat_ws(' ', 'index', tablename, indexdef) FROM pg_indexes WHERE schemaname = 'public'
        ) AS catalog(described)
        """;

    private const string WaitingForALock = "SELECT count(*) FROM pg_locks WHERE NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())";

    private static readonly string[] Places = ["version", "candidate", "version in use", "detection", "action", "chapters"];

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-CS-002: one detection is left of each recording, as it was made: the one by the version in use, though another was detected later, and where that version detected nothing the one detected last")]
    public async Task OneDetectionIsLeftOfEachRecording()
    {
        Guid byTheVersionInUse = Guid.NewGuid();
        Guid neverByTheVersionInUse = Guid.NewGuid();
        Guid twiceAtOnce = Guid.NewGuid();
        Guid once = Guid.NewGuid();
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Retired", trained: 1, adopted: 2, retired: 4),
            Version(2, "Active", trained: 3, adopted: 4),
            Version(3, "Candidate", trained: 5),
            Detection(byTheVersionInUse, 1, day: 2),
            Detection(byTheVersionInUse, 2, day: 4),
            Detection(byTheVersionInUse, 3, day: 6),
            Detection(neverByTheVersionInUse, 1, day: 8),
            Detection(neverByTheVersionInUse, 3, day: 7),
            Detection(twiceAtOnce, 1, day: 9),
            Detection(twiceAtOnce, 3, day: 9),
            Detection(once, 3, day: 7));
        string[] made = await MadeAsync((byTheVersionInUse, 2), (neverByTheVersionInUse, 1), (once, 3));

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        Assert.Equal("4 4", await ScalarAsync("SELECT concat_ws(' ', count(*), count(DISTINCT recording_id)) FROM segment_detection"));
        Assert.Equal(made, await MadeAsync((byTheVersionInUse, 4), (neverByTheVersionInUse, 4), (once, 4)));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CS-002: a detection still being written when the migration starts is waited for, so that one is left of its recording too")]
    public async Task ADetectionStillBeingWrittenIsWaitedFor()
    {
        Guid recording = Guid.NewGuid();
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Retired", trained: 1, adopted: 2, retired: 4),
            Version(2, "Active", trained: 3, adopted: 4),
            Detection(recording, 1, day: 2));

        await WhileWritingAsync(Detection(recording, 2, day: 5), () => migrator.MigrateAsync(TheNewLearning, Cancel));

        Assert.Equal("1 3 10-05", await ScalarAsync("SELECT concat_ws(' ', count(*), max(model_version), to_char(max(detected_at) AT TIME ZONE 'UTC', 'MM-DD')) FROM segment_detection"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CS-003: the versions keep their numbers and say they were made when they were put in use, or when they were trained where they never were, and one version without a model is added after them")]
    public async Task TheVersionsKeepTheirNumbersAndWhenTheyWereMade()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Retired", trained: 1, adopted: 2, retired: 4),
            Version(2, "Active", trained: 3, adopted: 4),
            Version(5, "Candidate", trained: 6));

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        Assert.Equal("1 10-02 NULL, 2 10-04 NULL, 5 10-06 NULL, 6 now NULL", await ScalarAsync(Versions));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Theory(DisplayName = "BR-CS-003: the version added is numbered after the highest number found, wherever it stands: a version, the candidate or the version in use of a round, a detection, a viewer's action or the chapters of an encode")]
    [InlineData("version")]
    [InlineData("candidate")]
    [InlineData("version in use")]
    [InlineData("detection")]
    [InlineData("action")]
    [InlineData("chapters")]
    public async Task TheVersionAddedFollowsTheHighestNumberFound(string highest)
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            ["SET LOCAL session_replication_role = replica", .. Places.Select((place, at) => Naming(place, place == highest ? 40 : at + 2))]);

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        Assert.Equal("41 NULL 2", await ScalarAsync("SELECT concat_ws(' ', number, coalesce(model::text, 'NULL'), (SELECT count(*) FROM segment_model_version)) FROM segment_model_version ORDER BY number DESC LIMIT 1"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CS-002: the detections left name the version added, so that no recording is detected again because of it, while one detected by earlier rules still waits")]
    public async Task TheDetectionsLeftNameTheVersionAdded()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(context, Version(1, "Active", trained: 1, adopted: 2));
        RecordingId byTheRules = await MatchedAsync(context);
        RecordingId byEarlierRules = await MatchedAsync(context);
        await RunAsync(Detection(byTheRules.Value, 1, day: 20), Detection(byEarlierRules.Value, 1, day: 20, rules: SegmentRules.Version - 1));

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        SegmentModelVersion inUse = await new SegmentModelVersionRepository(context).InUseAsync(Cancel);
        RecordingDetection left = (await new RecordingDetectionRepository(context).FindAsync(byTheRules, Cancel))!;
        DetectionWorklist worklist = new(context);

        Assert.Equal((2, null), (inUse.Number, inUse.Model));
        Assert.Equal((2, On(20), SegmentDetectionState.Marked), (left.ModelVersion, left.DetectedAt, left.State));

        await migrator.MigrateAsync(cancellationToken: Cancel);

        Assert.Equal(byEarlierRules, (await worklist.NextAsync(inUse.Number, [], Cancel))?.RecordingId);
        Assert.Null(await worklist.NextAsync(inUse.Number, [byEarlierRules], Cancel));
        Assert.Equal(byTheRules, (await worklist.NextAsync(inUse.Number + 1, [byEarlierRules], Cancel))?.RecordingId);

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CV-003: the viewers' actions and the chapters of the encodes still name the version they were made with, or none")]
    public async Task TheActionsAndTheChaptersStillNameTheirVersion()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Retired", trained: 1, adopted: 2, retired: 4),
            Version(2, "Active", trained: 3, adopted: 4),
            Skipped("1"),
            Skipped("2"),
            Skipped("NULL"),
            Encoded(1));

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        Assert.Equal("1 2 NULL", await ScalarAsync("SELECT string_agg(coalesce(model_version::text, 'NULL'), ' ' ORDER BY id) FROM segment_skip_event"));
        Assert.Equal("1", await ScalarAsync("SELECT string_agg(chapters_model_version::text, ' ') FROM encode_job"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CD-004: the rounds of the learning before are let go, so that none has read the recordings yet and today's is still to be taken")]
    public async Task TheRoundsAreLetGo()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Active", trained: 1, adopted: 2),
            "INSERT INTO segment_learning_round (day, taken_at) VALUES ('2026-10-01', '2026-10-01T00:00:00Z')",
            Round("2026-10-02", candidate: 2, inUse: "1"),
            "INSERT INTO segment_learning_round (day, taken_at, outcome) VALUES ('2026-10-03', '2026-10-03T00:00:00Z', 'NothingNew')");

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        SegmentLearningRoundRepository rounds = new(context);
        Assert.Equal("0", await ScalarAsync("SELECT count(*) FROM segment_learning_round"));
        Assert.Null(await rounds.LastReadAsync(Cancel));
        Assert.False(await rounds.TakenAsync(new DateOnly(2026, 10, 3), Cancel));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CS-003: a database made from nothing holds version 1 without a model, and no detection and no round")]
    public async Task ADatabaseMadeFromNothingHoldsTheFirstVersion()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);

        await context.GetService<IMigrator>().MigrateAsync(TheNewLearning, Cancel);

        Assert.Equal("1 now NULL", await ScalarAsync(Versions));
        Assert.Equal("0 0", await ScalarAsync("SELECT concat_ws(' ', (SELECT count(*) FROM segment_detection), (SELECT count(*) FROM segment_learning_round))"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "going back leaves every column, constraint and index as it was before the migration, and going up once more leaves them as the first time")]
    public async Task GoingBackLeavesTheSchemaAsItWas()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Active", trained: 1, adopted: 2),
            Detection(Guid.NewGuid(), 1, day: 3),
            Round("2026-10-04", candidate: 2, inUse: "1"));
        string[] before = await SchemaAsync();

        await migrator.MigrateAsync(TheNewLearning, Cancel);
        string[] forward = await SchemaAsync();
        await migrator.MigrateAsync(BeforeTheNewLearning, Cancel);
        string[] back = await SchemaAsync();
        await migrator.MigrateAsync(TheNewLearning, Cancel);
        string[] again = await SchemaAsync();

        Assert.NotEqual(before, forward);
        Assert.Equal(before, back);
        Assert.Equal(forward, again);

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CS-003: going back leaves each version a candidate of two kinds never put in use, trained when it was made, with weights and thresholds that can be read, and keeps the detections and the viewers' actions while the rounds are let go")]
    public async Task GoingBackLeavesCandidatesThatCanBeRead()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Retired", trained: 1, adopted: 2, retired: 4),
            Version(2, "Active", trained: 3, adopted: 4),
            Detection(Guid.NewGuid(), 2, day: 5),
            Skipped("1"));
        await migrator.MigrateAsync(TheNewLearning, Cancel);
        SegmentModelVersion learned = await new SegmentModelVersionRepository(context).AddAsync(HandMadeModels.ForBothThemes, On(20), Cancel);
        LearningFigures figures = new(new ThemeFigures(12, 3, 0.95), new ThemeFigures(11, 3, 0.9));
        await new SegmentLearningRoundRepository(context).TakeAsync(SegmentLearningRound.Rehydrate(new DateOnly(2026, 10, 19), On(20), SegmentTrainingOutcome.Adopted, learned.Number, figures), Cancel);
        await RunAsync(Detection(Guid.NewGuid(), learned.Number, day: 21), Skipped($"{learned.Number}"));
        string detections = await ScalarAsync(Detections);

        await migrator.MigrateAsync(BeforeTheNewLearning, Cancel);

        Assert.Equal(
            "1 Candidate 10-02, 2 Candidate 10-04, 3 Candidate now, 4 Candidate 10-20",
            await ScalarAsync(
                """
                SELECT string_agg(
                    concat_ws(' ', number, state, CASE WHEN trained_at > now() - interval '10 minutes' THEN 'now' ELSE to_char(trained_at AT TIME ZONE 'UTC', 'MM-DD') END),
                    ', ' ORDER BY number)
                FROM segment_model_version
                """));
        Assert.Equal(
            "4",
            await ScalarAsync(
                """
                SELECT count(*) FROM segment_model_version
                WHERE NOT by_hand AND NOT built_in AND kinds = 2
                  AND weights = '{"classes": {"Break": {"bias": 0, "features": {}}}}'
                  AND thresholds = '{"silenceDbfs": -55, "blackLevel": 0.1, "sceneChange": 0.3, "gridToleranceSec": 1, "gridPenalty": -3, "lambda": 1, "lambdaStation": 10, "lambdaSeries": 10}'
                  AND station_offsets = '{}' AND series_offsets = '{}' AND standardisation = '{}'
                  AND num_nonnulls(adopted_at, retired_at, chosen_by_hand_at, rolled_back_at, evidence, metrics, rollback, stations) = 0
                """));
        Assert.Equal(detections, await ScalarAsync(Detections));
        Assert.Equal("1 4", await ScalarAsync("SELECT string_agg(model_version::text, ' ' ORDER BY id) FROM segment_skip_event"));
        Assert.Equal("0", await ScalarAsync("SELECT count(*) FROM segment_learning_round"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CD-004: a round still being written when going back starts is waited for, and is let go with the others")]
    public async Task ARoundStillBeingWrittenIsWaitedForGoingBack()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(context, Version(1, "Active", trained: 1, adopted: 2));
        await migrator.MigrateAsync(TheNewLearning, Cancel);

        await WhileWritingAsync(
            "INSERT INTO segment_learning_round (day, taken_at, outcome) VALUES ('2026-10-19', '2026-10-19T00:00:00Z', 'NotYet')",
            () => migrator.MigrateAsync(BeforeTheNewLearning, Cancel));

        Assert.Equal("0", await ScalarAsync("SELECT count(*) FROM segment_learning_round"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CS-003: going up once more keeps the numbers and when each version was made, adds another version without a model after the highest, and leaves one detection of each recording naming it")]
    public async Task GoingUpOnceMoreAddsAnotherVersion()
    {
        Guid detectedAgain = Guid.NewGuid();
        Guid detectedOnce = Guid.NewGuid();
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await BeforeTheNewLearningAsync(
            context,
            Version(1, "Active", trained: 1, adopted: 2),
            Detection(detectedAgain, 1, day: 3),
            Detection(detectedOnce, 1, day: 3));
        await migrator.MigrateAsync(TheNewLearning, Cancel);
        await migrator.MigrateAsync(BeforeTheNewLearning, Cancel);
        await RunAsync(
            Version(3, "Active", trained: 5, adopted: 6),
            Detection(detectedAgain, 3, day: 7),
            Round("2026-10-08", candidate: 2, inUse: "3"));
        string[] made = await MadeAsync((detectedAgain, 3), (detectedOnce, 2));

        await migrator.MigrateAsync(TheNewLearning, Cancel);

        Assert.Equal("1 10-02 NULL, 2 now NULL, 3 10-06 NULL, 4 now NULL", await ScalarAsync(Versions));
        Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM segment_detection"));
        Assert.Equal(made, await MadeAsync((detectedAgain, 4), (detectedOnce, 4)));
        Assert.Equal("0", await ScalarAsync("SELECT count(*) FROM segment_learning_round"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static async Task<IMigrator> BeforeTheNewLearningAsync(CarinaDbContext context, params string[] rows)
    {
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheNewLearning, Cancel);
        await RunAsync(rows);

        return migrator;
    }

    private static async Task<RecordingId> MatchedAsync(CarinaDbContext context)
    {
        RecordingId id = RecordingId.New();
        DateTime began = On(18);
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_003), new ServiceId(60_003), new EventId(8_900), began),
            new OutputRoot("bulk"),
            RecordingFileName.For(id, ".m2ts"),
            began,
            began.AddHours(1),
            new ProgrammeSnapshot("架空の番組", "架空のあらすじ", string.Empty, [new ProgrammeGenre(7, 0)], began, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            began);
        recording.Wrote(HalfAnHour);
        recording.Abort(began + HalfAnHour);
        recording.Settle(RecordingOutcome.Complete, 3_400_000, began + HalfAnHour);

        LearningExtraction read = LearningExtraction.Waiting(
            id,
            new ProgrammeCopy(new NetworkId(1), new ServiceId(1), began, began + HalfAnHour, began, "架空の物語 #1", [], [], 1, AudioMode.Stereo, "架空の物語"),
            began);
        read.Read(ExtractionVersion.Current, began);
        read.Reached(HalfAnHour, began.AddMinutes(30));
        read.Finish(began.AddMinutes(31));
        read.Matched(began.AddMinutes(32));

        context.Add(recording);
        await context.SaveChangesAsync(Cancel);
        await new LearningExtractionRepository(context).AddAsync(read, Cancel);

        return id;
    }

    private static string Naming(string place, int number) => place switch
    {
        "version" => Version(number, "Candidate", trained: 1),
        "candidate" => Round("2026-10-01", candidate: number, inUse: "NULL"),
        "version in use" => Round("2026-10-02", candidate: 1, inUse: $"{number}"),
        "detection" => Detection(Guid.NewGuid(), number, day: 3),
        "action" => Skipped($"{number}"),
        _ => Encoded(number),
    };

    private static string Version(int number, string state, int trained, int? adopted = null, int? retired = null)
        => $$"""
            INSERT INTO segment_model_version (number, state, by_hand, kinds, weights, station_offsets, series_offsets, thresholds, standardisation, trained_at, adopted_at, retired_at)
            VALUES ({{number}}, '{{state}}', false, 2, '{{Weights}}', '{}', '{}', '{}', '{{Scales}}', {{Day(trained)}}, {{Day(adopted)}}, {{Day(retired)}})
            """;

    private static string Detection(Guid recording, int version, int day, int rules = SegmentRules.Version)
        => $$"""
            INSERT INTO segment_detection (recording_id, model_version, state, segments, cm_share, snaps, extraction_version, catalog_until, detected_at, rules_version, programme_from)
            VALUES (
                '{{recording}}', {{version}}, 'Marked',
                '[{"startsAtSec": 0, "endsAtSec": {{900 + version}}, "kind": "Programme", "probability": 0.9}, {"startsAtSec": {{900 + version}}, "endsAtSec": 1800, "kind": "Break", "probability": 0.8}]',
                0.5, '[{{900 + version}}]', 2, {{Day(day)}}, {{Day(day)}}, {{rules}}, interval '{{version}} seconds')
            """;

    private static string Round(string day, int candidate, string inUse)
        => $$"""
            INSERT INTO segment_learning_round (day, taken_at, candidate, outcome, verdict, in_use_version, in_use_metrics, candidate_metrics, candidate_evidence)
            VALUES ('{{day}}', '{{day}}T00:00:00Z', {{candidate}}, 'Kept', 'NoBetterAtBoundaries', {{inUse}}, '{}', '{}', '{}')
            """;

    private static string Skipped(string version)
        => $"INSERT INTO segment_skip_event (recording_id, happened_at, event, kind, from_at, to_at, model_version) VALUES (gen_random_uuid(), now(), 'Skipped', 'Break', interval '30 seconds', interval '60 seconds', {version})";

    private static string Encoded(int version)
    {
        Guid recording = Guid.NewGuid();

        return $"""
            INSERT INTO encode_profile (id, label, codec, resolution, deinterlace, rate_factor, quantiser, defined_at)
            VALUES ('{Profile}', 'Viewing', 'H264', 'AsSource', 'Leave', 23, 24, {Day(1)});
            INSERT INTO encode_destination (id, label, output_root, default_profile_id, defined_at)
            VALUES ('{Destination}', 'Shelf', 'encodes', '{Profile}', {Day(1)});
            INSERT INTO encode_job (
                id, recording_id, profile_id, destination_id, output_root, status, attempt, queued_at, started_at, ended_at, artefact_name,
                chapters_detector, chapters_verdict, chapters_break_share, chapters_decided_at, chapters_model_version)
            VALUES (
                gen_random_uuid(), '{recording}', '{Profile}', '{Destination}', 'encodes', 'Completed', 1, {Day(2)}, {Day(2)}, {Day(3)}, '{recording:N}.{Guid.Parse(Profile):N}.mp4',
                'Segments', 'Marked', 0.2, {Day(3)}, {version})
            """;
    }

    private static DateTime On(int day) => new(2026, 10, day, 0, 0, 0, DateTimeKind.Utc);

    private static string Day(int? day) => day is null ? "NULL" : $"timestamptz '2026-10-{day:00} 00:00:00+00'";

    private static string Scratch()
    {
        string connection = Environment.GetEnvironmentVariable(CarinaDbContextFactory.ConnectionStringVariable)
                            ?? throw new InvalidOperationException($"{CarinaDbContextFactory.ConnectionStringVariable} names the database the tests make theirs beside.");

        return new NpgsqlConnectionStringBuilder(connection) { Database = ScratchDatabase }.ConnectionString;
    }

    private static async Task<NpgsqlConnection> OpenAsync()
    {
        NpgsqlConnection connection = new(Scratch());
        await connection.OpenAsync(Cancel);

        return connection;
    }

    private static async Task RunAsync(params string[] statements)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Cancel);

        foreach (string statement in statements)
        {
            await using NpgsqlCommand running = new(statement, connection);
            await running.ExecuteNonQueryAsync(Cancel);
        }

        await transaction.CommitAsync(Cancel);
    }

    private static async Task WhileWritingAsync(string row, Func<Task> migrate)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Cancel);
        await using NpgsqlCommand writing = new(row, connection);
        await writing.ExecuteNonQueryAsync(Cancel);
        Task migrating = migrate();

        while (!migrating.IsCompleted && await ScalarAsync(WaitingForALock) is "0")
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), Cancel);
        }

        await transaction.CommitAsync(Cancel);
        await migrating;
    }

    private static async Task<string> ScalarAsync(string sql)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand reading = new(sql, connection);

        return Convert.ToString(await reading.ExecuteScalarAsync(Cancel), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static async Task<string[]> SchemaAsync()
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand reading = new(Schema, connection);

        return (string[])(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task<string[]> MadeAsync(params (Guid Recording, int Version)[] detections)
    {
        List<string> made = [];

        foreach ((Guid recording, int version) in detections)
        {
            made.Add(await ScalarAsync($"SELECT (to_jsonb(detection) - 'model_version')::text FROM segment_detection AS detection WHERE recording_id = '{recording}' AND model_version = {version}"));
        }

        return [.. made];
    }
}

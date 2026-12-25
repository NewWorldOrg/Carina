using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SegmentDetectionSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    private const string OneStretch = """'[{"kind": "Programme", "startsAtSec": 0, "endsAtSec": 1800}]'""";

    private const string TwoStretches = """'[{"kind": "Programme", "startsAtSec": 0, "endsAtSec": 900}, {"kind": "Break", "startsAtSec": 900, "endsAtSec": 1800}]'""";

    private static readonly DateTime Noon = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly AdoptedModel ForTheEnding = new(new ThemeModel(EachClue(0.25), -1.5, EachClue(-0.5), EachClue(2)), [SegmentKind.Ending]);

    private int nextEvent = 8_100;

    [Fact(DisplayName = "BR-CS-003: from the start version 1 is the only one and the one in use, with no model")]
    public async Task TheVersionWithoutAModelIsInUseFromTheStart()
    {
        await using CarinaDbContext context = Context();

        SegmentModelVersion inUse = await new SegmentModelVersionRepository(context).InUseAsync(CancellationToken.None);

        Assert.Equal((SegmentModelVersion.FirstNumber, null), (inUse.Number, inUse.Model));
        Assert.Equal("1 NULL", await ScalarAsync("SELECT string_agg(concat_ws(' ', number, coalesce(model::text, 'NULL')), ', ' ORDER BY number) FROM segment_model_version"));
    }

    [Fact(DisplayName = "BR-CS-003: a version added takes the number after the highest and is the one in use, with its model read back as it was written or with none, and the ones before it are kept")]
    public async Task TheVersionInUseIsTheHighestNumber()
    {
        await using CarinaDbContext context = Context();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        SegmentModelVersionRepository versions = new(context);

        await versions.AddAsync(ForTheEnding, Noon, CancellationToken.None);
        SegmentModelVersion learned = await versions.InUseAsync(CancellationToken.None);
        await versions.AddAsync(null, Noon.AddDays(1), CancellationToken.None);
        SegmentModelVersion wentBack = await versions.InUseAsync(CancellationToken.None);

        Assert.Equal((2, Noon), (learned.Number, learned.MadeAt));
        Assert.Equal(ForTheEnding.Kinds, learned.Model?.Kinds);
        Assert.Equal(ForTheEnding.Model.Intercept, learned.Model?.Model.Intercept);
        Assert.Equal(ForTheEnding.Model.Weights, learned.Model?.Model.Weights);
        Assert.Equal(ForTheEnding.Model.Means, learned.Model?.Model.Means);
        Assert.Equal(ForTheEnding.Model.Deviations, learned.Model?.Model.Deviations);
        Assert.Equal((3, Noon.AddDays(1), null), (wentBack.Number, wentBack.MadeAt, wentBack.Model));
        Assert.Equal(
            "1 NULL, 2 object, 3 NULL",
            await ScalarAsync(Joined(context), "SELECT string_agg(concat_ws(' ', number, coalesce(jsonb_typeof(model), 'NULL')), ', ' ORDER BY number) FROM segment_model_version"));
        Assert.Equal(
            "t t 12 t",
            await ScalarAsync(
                Joined(context),
                """
                SELECT concat_ws(' ',
                    model->'kinds' = '["Ending"]'::jsonb,
                    model->'intercept' = '-1.5'::jsonb,
                    (SELECT count(*) FROM jsonb_object_keys(model->'clues')),
                    model#>'{clues,Likeness}' = '{"weight": 0.75, "mean": -1.5, "deviation": 6}'::jsonb)
                FROM segment_model_version WHERE number = 2
                """));

        await transaction.RollbackAsync();
    }

    [Theory(DisplayName = "BR-CS-003: the version table refuses a number below 1, a number already kept, a model that is no object, and a version that does not say when it was made")]
    [InlineData("0", "now()", "NULL", PostgresErrorCodes.CheckViolation, "ck_segment_model_version_number")]
    [InlineData("1", "now()", "NULL", PostgresErrorCodes.UniqueViolation, "pk_segment_model_version")]
    [InlineData("9", "now()", "'[]'", PostgresErrorCodes.CheckViolation, "ck_segment_model_version_model")]
    [InlineData("9", "now()", "'null'", PostgresErrorCodes.CheckViolation, "ck_segment_model_version_model")]
    [InlineData("9", "NULL", "NULL", PostgresErrorCodes.NotNullViolation, "made_at")]
    public async Task TheVersionTableRefusesWhatDoesNotHold(string number, string madeAt, string model, string state, string refusedBy)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(connection, $"INSERT INTO segment_model_version (number, made_at, model) VALUES ({number}, {madeAt}, {model})"));

        Assert.Equal((state, refusedBy), (refused.SqlState, refused.ConstraintName ?? refused.ColumnName));
    }

    [Theory(DisplayName = "BR-CS-003: the version table keeps a version with a number not kept yet, with a model that is an object or with none")]
    [InlineData("2", "NULL")]
    [InlineData("9", "'{}'")]
    public async Task TheVersionTableKeepsWhatHolds(string number, string model)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();

        Assert.Equal(1, await ExecuteAsync(connection, $"INSERT INTO segment_model_version (number, made_at, model) VALUES ({number}, now(), {model})"));

        await transaction.RollbackAsync();
    }

    [Fact(DisplayName = "BR-CS-002: a recording not detected, one where only the programme was found and one with breaks marked are three different answers")]
    public async Task NotDetectedNothingFoundAndMarkedAreDifferentAnswers()
    {
        RecordingId notDetected = RecordingId.New();
        RecordingId plain = RecordingId.New();
        RecordingId withBreaks = RecordingId.New();
        RecordingDetection nothing = Detection(plain, ProgrammeAlone());
        RecordingDetection marked = Detection(
            withBreaks,
            SegmentDetection.Judged(
                [Span(0, 912.3, SegmentKind.Programme, 0.98), Span(912.3, 1002.3, SegmentKind.Break, 0.93), Span(1002.3, 1800, SegmentKind.Programme, 0.99)],
                HalfAnHour,
                [TimeSpan.FromSeconds(912.28), TimeSpan.FromSeconds(912.31), TimeSpan.FromSeconds(1002.3)],
                TimeSpan.FromSeconds(12.35)));

        await KeepAsync(nothing);
        await KeepAsync(marked);

        Assert.Null(await FindAsync(notDetected));
        RecordingDetection keptNothing = (await FindAsync(plain))!;
        RecordingDetection keptMarked = (await FindAsync(withBreaks))!;
        Assert.Equal(SegmentDetectionState.NothingFound, keptNothing.State);
        Assert.Equal(0, keptNothing.CmShare);
        Assert.Equal(nothing.Segments, keptNothing.Segments);
        Assert.Equal(SegmentDetectionState.Marked, keptMarked.State);
        Assert.Equal(marked.Segments, keptMarked.Segments);
        Assert.Equal(90d / 1787.65, keptMarked.CmShare, 12);
        Assert.Equal(marked.Snaps, keptMarked.Snaps);
        Assert.Equal((2, Noon.AddMinutes(-1), Noon), (keptMarked.ExtractionVersionNumber, keptMarked.CatalogUntil, keptMarked.DetectedAt));
        Assert.Equal((SegmentRules.Version, TimeSpan.FromSeconds(12.35)), (keptMarked.RulesVersion, keptMarked.ProgrammeFrom));
        Assert.Equal((SegmentRules.Version, null), (keptNothing.RulesVersion, keptNothing.ProgrammeFrom));
        Assert.Equal(
            "t t",
            await ScalarAsync(
                $$"""
                SELECT concat_ws(' ',
                    segments = '[{"startsAtSec": 0, "endsAtSec": 912.3, "kind": "Programme", "probability": 0.98}, {"startsAtSec": 912.3, "endsAtSec": 1002.3, "kind": "Break", "probability": 0.93}, {"startsAtSec": 1002.3, "endsAtSec": 1800, "kind": "Programme", "probability": 0.99}]'::jsonb,
                    snaps = '[912.28, 912.31, 1002.3]'::jsonb)
                FROM segment_detection WHERE recording_id = '{{withBreaks.Value}}'
                """));
    }

    [Fact(DisplayName = "BR-CS-002: a sequence thrown away is kept as it was, with the share breaks took")]
    public async Task ASequenceThrownAwayIsKept()
    {
        RecordingId recording = RecordingId.New();

        await KeepAsync(Detection(recording, SegmentDetection.Judged([Span(0, 600, SegmentKind.Programme, 0.6), Span(600, 1800, SegmentKind.Break, 0.8)], HalfAnHour, [])));

        RecordingDetection kept = (await FindAsync(recording))!;
        Assert.Equal(SegmentDetectionState.Discarded, kept.State);
        Assert.Equal(2, kept.Segments.Count);
        Assert.Equal(1200d / 1800, kept.CmShare, 12);
    }

    [Fact(DisplayName = "BR-CS-002: one detection is kept of a recording: one made again replaces the whole of the one kept, whichever version of the model made it")]
    public async Task OneDetectionIsKeptOfARecording()
    {
        RecordingId recording = RecordingId.New();
        RecordingDetection madeAgain = RecordingDetection.Of(
            recording,
            1,
            SegmentDetection.Judged(
                [Span(0, 300, SegmentKind.Programme, 0.9), Span(300, 360, SegmentKind.Break, 0.8), Span(360, 1800, SegmentKind.Programme, 0.9)],
                HalfAnHour,
                [TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(360)],
                TimeSpan.FromSeconds(9)),
            3,
            Noon.AddMinutes(50),
            Noon.AddHours(1));
        await KeepAsync(Detection(recording, ProgrammeAlone()));

        await KeepAsync(madeAgain);

        Assert.Equal("1", await ScalarAsync($"SELECT count(*) FROM segment_detection WHERE recording_id = '{recording.Value}'"));
        AssertSame(madeAgain, await FindAsync(recording));

        await using CarinaDbContext context = Context();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        RecordingDetectionRepository detections = new(context);
        SegmentModelVersion learned = await new SegmentModelVersionRepository(context).AddAsync(ForTheEnding, Noon.AddHours(2), CancellationToken.None);
        RecordingDetection byTheVersionLearned = Detection(recording, ProgrammeAlone(), at: Noon.AddHours(3), version: learned.Number);
        await detections.KeepAsync(byTheVersionLearned, CancellationToken.None);

        Assert.Equal("1", await ScalarAsync(Joined(context), $"SELECT count(*) FROM segment_detection WHERE recording_id = '{recording.Value}'"));
        AssertSame(byTheVersionLearned, await detections.FindAsync(recording, CancellationToken.None));

        await transaction.RollbackAsync();
    }

    [Fact(DisplayName = "BR-CS-002: a second detection of a recording is refused by the key, whichever version it names, while each other recording has its own")]
    public async Task ASecondDetectionOfARecordingIsRefused()
    {
        RecordingId recording = RecordingId.New();
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        await ExecuteAsync(connection, Version(32));

        Assert.Equal(1, await ExecuteAsync(connection, Row(("recording_id", $"'{recording.Value}'"))));
        Assert.Equal(1, await ExecuteAsync(connection, Row(("recording_id", $"'{RecordingId.New().Value}'"))));
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(connection, Row(("recording_id", $"'{recording.Value}'"), ("model_version", "32"))));

        Assert.Equal((PostgresErrorCodes.UniqueViolation, "pk_segment_detection"), (refused.SqlState, refused.ConstraintName));

        await transaction.RollbackAsync();
    }

    [Fact(DisplayName = "BR-CD-002: the detections outlive the recording they were made of")]
    public async Task TheDetectionsOutliveTheRecording()
    {
        Recording recording = await RecordedAsync();
        await KeepAsync(Detection(recording.Id, ProgrammeAlone()));

        await using (NpgsqlConnection connection = await database.OpenAsync())
        {
            await using var erasing = new NpgsqlCommand("DELETE FROM recording WHERE id = @recording", connection);
            erasing.Parameters.AddWithValue("recording", recording.Id.Value);
            Assert.Equal(1, await erasing.ExecuteNonQueryAsync());
        }

        Assert.NotNull(await FindAsync(recording.Id));
    }

    [Fact(DisplayName = "a detection names a version of the model that is kept, and the version is never removed while a detection names it")]
    public async Task AVersionNamedByADetectionIsNotRemoved()
    {
        const string Named = "fk_segment_detection_segment_model_version_model_version";
        await KeepAsync(Detection(RecordingId.New(), ProgrammeAlone()));
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException unkept = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row(("model_version", "33"))));
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, "DELETE FROM segment_model_version WHERE number = 1"));

        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, Named), (unkept.SqlState, unkept.ConstraintName));
        Assert.Equal((PostgresErrorCodes.RestrictViolation, Named), (refused.SqlState, refused.ConstraintName));

        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        await ExecuteAsync(connection, Version(33));
        await ExecuteAsync(connection, Version(34));

        Assert.Equal(1, await ExecuteAsync(connection, Row(("model_version", "33"))));
        Assert.Equal(1, await ExecuteAsync(connection, "DELETE FROM segment_model_version WHERE number = 34"));

        await transaction.RollbackAsync();
    }

    [Theory(DisplayName = "the detection table refuses a state it does not know, stretches or boundary candidates that are no list, a share outside 0 to 1, a version of the extraction below 1 or of the rules below 0, and a programme that starts with its recording")]
    [InlineData("state", "'Answered'", "ck_segment_detection_state")]
    [InlineData("segments", "'{}'", "ck_segment_detection_segments")]
    [InlineData("snaps", "'{}'", "ck_segment_detection_segments")]
    [InlineData("cm_share", "-0.001", "ck_segment_detection_cm_share")]
    [InlineData("cm_share", "1.001", "ck_segment_detection_cm_share")]
    [InlineData("extraction_version", "0", "ck_segment_detection_extraction_version")]
    [InlineData("rules_version", "-1", "ck_segment_detection_rules_version")]
    [InlineData("programme_from", "interval '0'", "ck_segment_detection_programme_from")]
    public async Task TheDetectionTableRefusesWhatDoesNotHold(string column, string value, string constraint)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row((column, value))));

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (refused.SqlState, refused.ConstraintName));
    }

    [Theory(DisplayName = "the detection table keeps every state it knows, a share from 0 to 1, a version of the extraction from 1 and of the rules from 0, and a programme that starts after its recording or at no known moment")]
    [InlineData("state", "'Marked'")]
    [InlineData("state", "'NothingFound'")]
    [InlineData("state", "'Discarded'")]
    [InlineData("snaps", "'[0, 900]'")]
    [InlineData("cm_share", "0")]
    [InlineData("cm_share", "1")]
    [InlineData("extraction_version", "1")]
    [InlineData("rules_version", "0")]
    [InlineData("programme_from", "interval '1 microsecond'")]
    [InlineData("programme_from", "NULL")]
    public async Task TheDetectionTableKeepsWhatHolds(string column, string value)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();

        Assert.Equal(1, await ExecuteAsync(connection, Row((column, value))));

        await transaction.RollbackAsync();
    }

    [Theory(DisplayName = "breaks are marked in two stretches at least, and a detection that marks none holds one at least")]
    [InlineData("'Marked'", TwoStretches, OneStretch)]
    [InlineData("'NothingFound'", OneStretch, "'[]'")]
    [InlineData("'Discarded'", OneStretch, "'[]'")]
    public async Task ADetectionHoldsTheStretchesItsStateNeeds(string state, string enough, string tooFew)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();

        Assert.Equal(1, await ExecuteAsync(connection, Row(("state", state), ("segments", enough))));
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row(("state", state), ("segments", tooFew))));

        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_segment_detection_segments"), (refused.SqlState, refused.ConstraintName));

        await transaction.RollbackAsync();
    }

    [Fact(DisplayName = "the recordings waiting to be detected are the ones still kept, with something read of them, matched since they last changed and not detected since by the version in use, the most recently started first; one matched again waits again")]
    public async Task TheRecordingsWaitingToBeDetected()
    {
        Recording older = await RecordedAsync();
        Recording newer = await RecordedAsync();
        Recording unmatched = await RecordedAsync();
        Recording detected = await RecordedAsync();
        Recording passed = await RecordedAsync();
        Recording changedSince = await RecordedAsync();
        Recording nothingRead = await RecordedAsync();
        RecordingId thrownAway = RecordingId.New();
        await ReadAsync(older.Id, Noon.AddDays(-3), matched: true);
        await ReadAsync(newer.Id, Noon.AddDays(-2), matched: true);
        await ReadAsync(unmatched.Id, Noon.AddDays(-1), matched: false);
        await ReadAsync(detected.Id, Noon.AddDays(-1), matched: true);
        await ReadAsync(passed.Id, Noon.AddDays(-1).AddMinutes(30), matched: true);
        await ReadAsync(thrownAway, Noon, matched: true);
        await AddAsync(Done(changedSince.Id, HalfAnHour, matchedAt: Noon.AddMinutes(30)));
        await AddAsync(Done(nothingRead.Id, TimeSpan.Zero, matchedAt: Noon.AddMinutes(32)));
        await KeepAsync(Detection(detected.Id, ProgrammeAlone(), at: Noon.AddDays(1)));

        Assert.Equal(newer.Id, (await NextAsync(1, [passed.Id]))?.RecordingId);
        Assert.Equal(older.Id, (await NextAsync(1, [passed.Id, newer.Id]))?.RecordingId);
        Assert.Null(await NextAsync(1, [passed.Id, newer.Id, older.Id]));
        Assert.Equal(detected.Id, (await NextAsync(2, [passed.Id, newer.Id, older.Id]))?.RecordingId);

        await using NpgsqlConnection connection = await database.OpenAsync();
        await ExecuteAsync(
            connection,
            $"UPDATE segment_extraction SET updated_at = timestamptz '2026-10-20T12:00:00Z', matched_at = timestamptz '2026-10-20T12:00:00Z' WHERE recording_id = '{detected.Id.Value}'");

        Assert.Equal(detected.Id, (await NextAsync(1, [passed.Id, newer.Id, older.Id]))?.RecordingId);
    }

    [Fact(DisplayName = "BR-CD-020: a recording detected by earlier rules, or before the rules had a version, waits to be detected again until the rules in use detect it")]
    public async Task ARecordingDetectedByEarlierRulesWaits()
    {
        Recording recording = await RecordedAsync();
        await ReadAsync(recording.Id, Noon.AddDays(90), matched: true);
        await using NpgsqlConnection connection = await database.OpenAsync();
        await ExecuteAsync(
            connection,
            $$"""
            INSERT INTO segment_detection (recording_id, model_version, state, segments, cm_share, snaps, extraction_version, catalog_until, detected_at)
            VALUES ('{{recording.Id.Value}}', 1, 'NothingFound', '[{"kind": "Programme", "startsAtSec": 0, "endsAtSec": 1800}]', 0, '[]', 2, timestamptz '2027-06-01T00:00:00Z', timestamptz '2027-06-01T00:00:00Z')
            """);

        Assert.Equal((0, null), ((await FindAsync(recording.Id))!.RulesVersion, (await FindAsync(recording.Id))!.ProgrammeFrom));
        Assert.Equal(recording.Id, (await NextAsync(1, []))?.RecordingId);

        await KeepAsync(Detection(recording.Id, ProgrammeAlone(), at: Noon.AddDays(120)));

        Assert.NotEqual(recording.Id, (await NextAsync(1, []))?.RecordingId);

        await ExecuteAsync(connection, $"DELETE FROM recording WHERE id = '{recording.Id.Value}'");
    }

    [Fact(DisplayName = "BR-CS-002: a recording detected with an earlier version of the model than the one in use waits to be detected again, and the detection kept stays until the one made with the version in use takes its place")]
    public async Task ARecordingDetectedWithAnEarlierVersionWaits()
    {
        Recording recording = await RecordedAsync();
        await ReadAsync(recording.Id, Noon.AddDays(180), matched: true);
        await using CarinaDbContext context = Context();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        RecordingDetectionRepository detections = new(context);
        DetectionWorklist worklist = new(context);
        await detections.KeepAsync(Detection(recording.Id, ProgrammeAlone(), at: Noon.AddDays(181)), CancellationToken.None);

        Assert.NotEqual(recording.Id, (await worklist.NextAsync(1, [], CancellationToken.None))?.RecordingId);

        SegmentModelVersion learned = await new SegmentModelVersionRepository(context).AddAsync(ForTheEnding, Noon.AddDays(182), CancellationToken.None);

        Assert.Equal(recording.Id, (await worklist.NextAsync(learned.Number, [], CancellationToken.None))?.RecordingId);
        RecordingDetection meanwhile = (await detections.FindAsync(recording.Id, CancellationToken.None))!;
        Assert.Equal((1, Noon.AddDays(181)), (meanwhile.ModelVersion, meanwhile.DetectedAt));

        await detections.KeepAsync(Detection(recording.Id, ProgrammeAlone(), at: Noon.AddDays(183), version: learned.Number), CancellationToken.None);

        Assert.NotEqual(recording.Id, (await worklist.NextAsync(learned.Number, [], CancellationToken.None))?.RecordingId);
        Assert.NotEqual(recording.Id, (await worklist.NextAsync(1, [], CancellationToken.None))?.RecordingId);

        await transaction.RollbackAsync();
        await ScalarAsync($"DELETE FROM recording WHERE id = '{recording.Id.Value}'");
    }

    [Fact(DisplayName = "the records named are read when read to their end or as far as they could be, the earliest started first")]
    public async Task TheRecordsNamedAreReadWhenRead()
    {
        RecordingId later = RecordingId.New();
        RecordingId earlier = RecordingId.New();
        RecordingId unread = RecordingId.New();
        RecordingId other = RecordingId.New();
        await ReadAsync(later, Noon.AddDays(50), matched: true, station: 9);
        await ReadAsync(earlier, Noon.AddDays(49), matched: false, station: 9);
        await ReadAsync(other, Noon.AddDays(48), matched: true, station: 9);
        await AddAsync(LearningExtraction.Waiting(unread, Copy(Noon.AddDays(47), 9), Noon.AddDays(47)));

        await using CarinaDbContext context = Context();
        IReadOnlyList<LearningExtraction> read = await new DetectionWorklist(context).RecordsAsync([later, earlier, unread, RecordingId.New()], CancellationToken.None);

        Assert.Equal([earlier, later], read.Select(record => record.RecordingId));
    }

    [Fact(DisplayName = "the learning data of the kinds asked for is read for the recording alone, by chunk, leaving out a chunk that cannot be read")]
    public async Task TheLearningDataOfTheKindsAskedForIsRead()
    {
        RecordingId recording = RecordingId.New();
        RecordingId other = RecordingId.New();
        await KeepAsync(Block(recording, LearningDataKind.Loudness, 1));
        await KeepAsync(Block(recording, LearningDataKind.Loudness, 0));
        await KeepAsync(Block(recording, LearningDataKind.SoundFingerprints, 0));
        await KeepAsync(Block(other, LearningDataKind.Loudness, 0));
        await using (NpgsqlConnection connection = await database.OpenAsync())
        {
            await ExecuteAsync(
                connection,
                $"INSERT INTO segment_learning_data (recording_id, kind, chunk, bytes, version_number, version_origin, written_at) VALUES ('{recording.Value}', {(short)LearningDataKind.Loudness}, 2, '\\x01'::bytea, 2, 'RecordingFile', now())");
        }

        await using CarinaDbContext context = Context();
        IReadOnlyList<LearningDataPart> parts = await new DetectionWorklist(context).PartsAsync(recording, [LearningDataKind.Loudness], CancellationToken.None);

        Assert.Equal([(LearningDataKind.Loudness, 0), (LearningDataKind.Loudness, 1)], parts.Select(part => (part.Kind, part.Index)));
    }

    private static IReadOnlyList<double> EachClue(double step) => [.. Enumerable.Range(1, ThemeModel.Clues).Select(clue => clue * step)];

    private static string Version(int number) => $"INSERT INTO segment_model_version (number, made_at) VALUES ({number}, now())";

    private static string Row(params (string Column, string Value)[] changed)
    {
        Dictionary<string, string> row = new(StringComparer.Ordinal)
        {
            ["recording_id"] = $"'{Guid.NewGuid()}'",
            ["model_version"] = "1",
            ["state"] = "'Marked'",
            ["segments"] = TwoStretches,
            ["cm_share"] = "0.5",
            ["snaps"] = "'[]'",
            ["extraction_version"] = "2",
            ["catalog_until"] = "now()",
            ["detected_at"] = "now()",
        };

        foreach ((string column, string value) in changed)
        {
            row[column] = value;
        }

        return $"INSERT INTO segment_detection ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})";
    }

    private static SegmentDetection ProgrammeAlone() => SegmentDetection.Judged([Span(0, 1800, SegmentKind.Programme, 0.97)], HalfAnHour, []);

    private static SegmentSpan Span(double starts, double ends, SegmentKind kind, double probability)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), kind, probability);

    private static RecordingDetection Detection(RecordingId recording, SegmentDetection detection, DateTime? at = null, int version = 1)
        => RecordingDetection.Of(recording, version, detection, 2, (at ?? Noon).AddMinutes(-1), at ?? Noon);

    private static void AssertSame(RecordingDetection expected, RecordingDetection? kept)
    {
        Assert.NotNull(kept);
        Assert.Equal(
            (expected.ModelVersion, expected.State, expected.CmShare, expected.ProgrammeFrom),
            (kept.ModelVersion, kept.State, kept.CmShare, kept.ProgrammeFrom));
        Assert.Equal(
            (expected.RulesVersion, expected.ExtractionVersionNumber, expected.CatalogUntil, expected.DetectedAt),
            (kept.RulesVersion, kept.ExtractionVersionNumber, kept.CatalogUntil, kept.DetectedAt));
        Assert.Equal(expected.Segments, kept.Segments);
        Assert.Equal(expected.Snaps, kept.Snaps);
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, string statement)
    {
        await using var command = new NpgsqlCommand(statement, connection);

        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(NpgsqlConnection connection, string query)
    {
        await using var command = new NpgsqlCommand(query, connection);

        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<string?> ScalarAsync(string query)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        return await ScalarAsync(connection, query);
    }

    private static NpgsqlConnection Joined(CarinaDbContext context) => (NpgsqlConnection)context.Database.GetDbConnection();

    private CarinaDbContext Context() => CarinaDbContextFactory.Create(database.ConnectionString);

    private async Task KeepAsync(RecordingDetection detection)
    {
        await using CarinaDbContext context = Context();

        await new RecordingDetectionRepository(context).KeepAsync(detection, CancellationToken.None);
    }

    private async Task<RecordingDetection?> FindAsync(RecordingId recording)
    {
        await using CarinaDbContext context = Context();

        return await new RecordingDetectionRepository(context).FindAsync(recording, CancellationToken.None);
    }

    private async Task<LearningExtraction?> NextAsync(int version, IReadOnlyCollection<RecordingId> passedOver)
    {
        await using CarinaDbContext context = Context();

        return await new DetectionWorklist(context).NextAsync(version, passedOver, CancellationToken.None);
    }

    private static ProgrammeCopy Copy(DateTime startedAt, int station = 1)
        => new(new NetworkId(station), new ServiceId(station), startedAt, startedAt.AddMinutes(30), startedAt, "架空の物語 #1", [], [], 1, AudioMode.Stereo, "架空の物語");

    private static LearningExtraction Done(RecordingId recording, TimeSpan readThrough, DateTime matchedAt)
        => LearningExtraction.Rehydrate(recording, LearningExtractionState.Done, ExtractionVersion.Current, readThrough, [], null, null, 0, Copy(Noon), Noon, Noon.AddMinutes(31), matchedAt);

    private static LearningDataBlock Block(RecordingId recording, LearningDataKind kind, int chunk)
    {
        LearningDataChunk sample = LearningDataChunk.Of(
            chunk,
            FrameClock.Of(30000, 1001, LearningData.ChunkStarts(chunk)),
            [.. Enumerable.Range(0, 64).Select(reading => (uint)reading * 2_654_435_761u)],
            [.. Enumerable.Range(0, 64).Select(reading => (byte)(reading % 200))],
            [],
            [],
            []);

        return LearningDataBlock.Of(recording, LearningDataPart.Of(sample, kind), ExtractionVersion.Current, Noon);
    }

    private async Task KeepAsync(LearningDataBlock block)
    {
        await using CarinaDbContext context = Context();

        await new LearningDataRepository(context).KeepAsync(block, CancellationToken.None);
    }

    private async Task AddAsync(LearningExtraction record)
    {
        await using CarinaDbContext context = Context();

        await new LearningExtractionRepository(context).AddAsync(record, CancellationToken.None);
    }

    private async Task ReadAsync(RecordingId recording, DateTime startedAt, bool matched, int station = 1)
    {
        LearningExtraction record = LearningExtraction.Waiting(recording, Copy(startedAt, station), startedAt);

        record.Read(ExtractionVersion.Current, startedAt);
        record.Reached(HalfAnHour, startedAt.AddMinutes(30));
        record.Finish(startedAt.AddMinutes(31));

        if (matched)
        {
            record.Matched(startedAt.AddMinutes(32));
        }

        await AddAsync(record);
    }

    private async Task<Recording> RecordedAsync()
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_001), new ServiceId(60_001), new EventId(nextEvent++), Noon),
            new OutputRoot("bulk"),
            RecordingFileName.For(id, ".m2ts"),
            Noon,
            Noon.AddHours(1),
            new ProgrammeSnapshot("架空の番組", "架空のあらすじ", string.Empty, [new ProgrammeGenre(7, 0)], Noon, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            Noon);

        recording.Wrote(HalfAnHour);
        recording.Abort(Noon.AddMinutes(30));
        recording.Settle(RecordingOutcome.Complete, 3_400_000, Noon.AddMinutes(30));

        await using CarinaDbContext context = Context();
        context.Add(recording);
        await context.SaveChangesAsync();

        return recording;
    }
}

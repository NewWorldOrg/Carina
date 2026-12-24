using System.Globalization;

using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SegmentLearningRoundSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    private const string ScratchDatabase = "carina_segment_learning_round_rollback_test";

    private const string BeforeTheRounds = "20261018181106_SkipButtonsAreOfferedFromAThresholdTheSettingsKeep";

    private const string BeforeWhatBecameOfThem = "20261019121457_VersionsWeighNothingTheCatalogHears";

    private const string BeforeTheVersionTheyMeasured = "20261021090000_AVersionMadeByHandTakesAdvertsInPods";

    private const string BeforeTheFiguresOfTheirCandidate = "20261023122253_AJobMakesAnArtefactLargerThanItsRecordingAgain";

    private const string WhileTheyKeptACandidate = "20261222085121_ADetectionSaysWhichRulesDecidedItAndWhereItsProgrammeStarted";

    private const string KeptWithACandidate =
        """
        INSERT INTO segment_learning_round (day, taken_at, candidate, outcome, verdict, in_use_metrics, in_use_version, candidate_metrics, candidate_evidence)
        VALUES ('2026-09-02', '2026-09-02T10:30:00Z', 3, 'Kept', 'NoBetterAtBoundaries', '{}', 1, '{}', '{}')
        """;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly LearningFigures Tried = new(new ThemeFigures(12, 3, 0.9375), new ThemeFigures(4, 1, 0.5));

    private static readonly string[] VersionsInUseOverTime =
    [
        """
        INSERT INTO segment_model_version (number, state, by_hand, kinds, weights, station_offsets, series_offsets, thresholds, standardisation, trained_at, adopted_at, retired_at, rolled_back_at, rollback) VALUES
            (1, 'Retired', false, 2, '{}', '{}', '{}', '{}', '{}', '2026-08-01T00:00:00Z', '2026-08-01T00:00:00Z', '2026-09-10T12:00:00Z', NULL, NULL),
            (2, 'Active', false, 2, '{}', '{}', '{}', '{}', '{}', '2026-09-01T00:00:00Z', '2026-09-28T03:00:20Z', NULL, NULL, NULL),
            (3, 'Retired', false, 2, '{}', '{}', '{}', '{}', '{}', '2026-09-15T00:00:00Z', '2026-09-20T12:00:00Z', '2026-09-28T03:00:20Z', '2026-09-28T03:00:20Z', '{}'::jsonb),
            (4, 'Retired', false, 2, '{}', '{}', '{}', '{}', '{}', '2026-09-30T00:00:00Z', '2026-10-01T00:00:00Z', '2026-10-03T00:00:00Z', NULL, NULL)
        """,
        """
        INSERT INTO segment_learning_round (day, taken_at, candidate, outcome, verdict, in_use_metrics) VALUES
            ('2026-07-02', '2026-07-01T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb),
            ('2026-08-16', '2026-08-15T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb),
            ('2026-09-13', '2026-09-12T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb),
            ('2026-09-26', '2026-09-25T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb),
            ('2026-09-28', '2026-09-28T03:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb),
            ('2026-09-30', '2026-09-29T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb),
            ('2026-10-01', '2026-09-30T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', NULL),
            ('2026-10-03', '2026-10-02T18:00:00Z', 5, 'Kept', 'TooLittleEvidence', '{}'::jsonb)
        """,
    ];

    [Fact(DisplayName = "BR-CD-004: the round of a day is taken once and kept, and a second taker of the same day is told it was not")]
    public async Task TheRoundOfADayIsTakenOnce()
    {
        DateTime at = new(2026, 9, 2, 10, 30, 0, DateTimeKind.Utc);
        SegmentLearningRound round = Round(at, SegmentTrainingOutcome.NothingNew);

        Assert.False(await TakenAsync(round.Day));
        Assert.True(await TakeAsync(round));
        Assert.False(await TakeAsync(Round(at.AddHours(5), SegmentTrainingOutcome.Failed)));
        Assert.True(await TakenAsync(round.Day));
        Assert.False(await TakenAsync(round.Day.AddDays(1)));
        Assert.Equal(
            "1 t NothingNew",
            await ScalarAsync("SELECT concat_ws(' ', count(*), bool_and(taken_at = '2026-09-02T10:30:00Z'::timestamptz), min(outcome)) FROM segment_learning_round WHERE day = '2026-09-02'"));
    }

    [Fact(DisplayName = "BR-CD-004: a second round of a day is refused by the key, while the next day has its own")]
    public async Task ASecondRoundOfADayIsRefused()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Cancel);

        Assert.Equal(1, await ExecuteAsync(connection, Row("2027-03-01")));
        Assert.Equal(1, await ExecuteAsync(connection, Row("2027-03-02")));
        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row("2027-03-01", "'Failed'")));

        Assert.Equal((PostgresErrorCodes.UniqueViolation, "pk_segment_learning_round"), (refusal.SqlState, refusal.ConstraintName));

        await transaction.RollbackAsync(Cancel);
    }

    [Theory(DisplayName = "BR-CD-004: the last round that read the recordings is the latest of those that had something new and did not fail")]
    [InlineData(SegmentTrainingOutcome.NothingNew, false)]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom, true)]
    [InlineData(SegmentTrainingOutcome.NotYet, true)]
    [InlineData(SegmentTrainingOutcome.Adopted, true)]
    [InlineData(SegmentTrainingOutcome.Unchanged, true)]
    [InlineData(SegmentTrainingOutcome.WentBack, true)]
    [InlineData(SegmentTrainingOutcome.Failed, false)]
    public async Task TheLastRoundThatReadTheRecordingsIsTheLatestOfThem(SegmentTrainingOutcome outcome, bool read)
    {
        DateTime first = new(2028, 3, 1, 18, 6, 0, DateTimeKind.Utc);
        await using CarinaDbContext context = Context();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(Cancel);
        SegmentLearningRoundRepository rounds = new(context);

        Assert.Null(await rounds.LastReadAsync(Cancel));

        await rounds.TakeAsync(Round(first, SegmentTrainingOutcome.NotYet), Cancel);
        await rounds.TakeAsync(Round(first.AddDays(1), outcome), Cancel);

        Assert.Equal(read ? first.AddDays(1) : first, await rounds.LastReadAsync(Cancel));

        await transaction.RollbackAsync(Cancel);
    }

    [Theory(DisplayName = "BR-CD-004: a round is kept with how it ended, the version it made and the figures of what it tried, and is read back with all three")]
    [InlineData(SegmentTrainingOutcome.NothingNew, "NothingNew NULL NULL")]
    [InlineData(SegmentTrainingOutcome.NothingToLearnFrom, "NothingToLearnFrom NULL NULL")]
    [InlineData(SegmentTrainingOutcome.NotYet, "NotYet NULL object")]
    [InlineData(SegmentTrainingOutcome.Adopted, "Adopted 4 object")]
    [InlineData(SegmentTrainingOutcome.Unchanged, "Unchanged NULL object")]
    [InlineData(SegmentTrainingOutcome.WentBack, "WentBack 4 object")]
    [InlineData(SegmentTrainingOutcome.Failed, "Failed NULL NULL")]
    public async Task ARoundIsKeptWithHowItEnded(SegmentTrainingOutcome outcome, string kept)
    {
        DateTime first = new(2028, 4, 1, 18, 6, 0, DateTimeKind.Utc);
        SegmentLearningRound round = Round(first.AddDays(1), outcome);
        await using CarinaDbContext context = Context();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(Cancel);
        SegmentLearningRoundRepository rounds = new(context);
        await rounds.TakeAsync(round, Cancel);
        await rounds.TakeAsync(Round(first, SegmentTrainingOutcome.NothingToLearnFrom), Cancel);

        SegmentLearningRound read = await context.Set<SegmentLearningRound>().AsNoTracking().SingleAsync(one => one.Day == new DateOnly(2028, 4, 3), Cancel);

        Assert.Equal((first.AddDays(1), outcome), (read.TakenAt, read.Outcome));
        Assert.Equal((round.Version, round.Figures), (read.Version, read.Figures));
        Assert.Equal(
            kept,
            await ScalarAsync(Joined(context), "SELECT concat_ws(' ', outcome, coalesce(version::text, 'NULL'), coalesce(jsonb_typeof(figures), 'NULL')) FROM segment_learning_round WHERE day = '2028-04-03'"));

        await transaction.RollbackAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CD-029: the figures shown are those of the latest round that tried what it learned, whatever came after it, kept for the opening and for the ending apart")]
    public async Task TheLatestFiguresAreReadBackWhateverCameAfterThem()
    {
        DateTime first = new(2028, 5, 1, 18, 6, 0, DateTimeKind.Utc);
        LearningFigures newer = new(new ThemeFigures(13, 4, 0.875), null);
        await using CarinaDbContext context = Context();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(Cancel);
        SegmentLearningRoundRepository rounds = new(context);

        Assert.Null(await rounds.LatestFiguresAsync(Cancel));

        await rounds.TakeAsync(Round(first, SegmentTrainingOutcome.NotYet), Cancel);
        await rounds.TakeAsync(Round(first.AddDays(1), SegmentTrainingOutcome.NothingNew), Cancel);
        await rounds.TakeAsync(Round(first.AddDays(2), SegmentTrainingOutcome.Failed), Cancel);

        Assert.Equal(Tried, await rounds.LatestFiguresAsync(Cancel));
        Assert.Equal(
            "t",
            await ScalarAsync(
                Joined(context),
                """
                SELECT concat_ws(' ', figures = '{"opening": {"right": 12, "series": 3, "rightShare": 0.9375}, "ending": {"right": 4, "series": 1, "rightShare": 0.5}}'::jsonb)
                FROM segment_learning_round WHERE day = '2028-05-02'
                """));

        await rounds.TakeAsync(Round(first.AddDays(3), SegmentTrainingOutcome.Unchanged, newer), Cancel);
        await rounds.TakeAsync(Round(first.AddDays(4), SegmentTrainingOutcome.NothingToLearnFrom), Cancel);

        Assert.Equal(newer, await rounds.LatestFiguresAsync(Cancel));

        await transaction.RollbackAsync(Cancel);
    }

    [Theory(DisplayName = "BR-CD-004: a round of every outcome kept names a version, numbered from the first, exactly when it made one")]
    [InlineData("'NothingNew'", "NULL", "1")]
    [InlineData("'NothingToLearnFrom'", "NULL", "1")]
    [InlineData("'NotYet'", "NULL", "1")]
    [InlineData("'Adopted'", "1", "NULL")]
    [InlineData("'Adopted'", "1", "0")]
    [InlineData("'Unchanged'", "NULL", "1")]
    [InlineData("'WentBack'", "1", "NULL")]
    [InlineData("'WentBack'", "1", "0")]
    [InlineData("'Failed'", "NULL", "1")]
    public async Task ARoundNamesAVersionExactlyWhenItMadeOne(string outcome, string version, string refused)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Cancel);

        Assert.Equal(1, await ExecuteAsync(connection, Row("2027-04-01", outcome, version)));
        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row("2027-04-02", outcome, refused)));

        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_segment_learning_round_version"), (refusal.SqlState, refusal.ConstraintName));

        await transaction.RollbackAsync(Cancel);
    }

    [Theory(DisplayName = "BR-CD-004: no round is kept as stopped, nor with an outcome no round ends in, nor without saying how it ended")]
    [InlineData("'Stopped'", PostgresErrorCodes.CheckViolation, "ck_segment_learning_round_outcome")]
    [InlineData("'Kept'", PostgresErrorCodes.CheckViolation, "ck_segment_learning_round_outcome")]
    [InlineData("'InUseChangedMeanwhile'", PostgresErrorCodes.CheckViolation, "ck_segment_learning_round_outcome")]
    [InlineData("'HeldAfterRollback'", PostgresErrorCodes.CheckViolation, "ck_segment_learning_round_outcome")]
    [InlineData("NULL", PostgresErrorCodes.NotNullViolation, "outcome")]
    public async Task NoRoundIsKeptAsStoppedOrInAWayNoRoundEnds(string outcome, string state, string refusedBy)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row("2027-05-01", outcome)));

        Assert.Equal((state, refusedBy), (refusal.SqlState, refusal.ConstraintName ?? refusal.ColumnName));
    }

    [Theory(DisplayName = "BR-CD-029: no round keeps figures that are no object, while one keeps an object and another none")]
    [InlineData("'[]'")]
    [InlineData("'null'")]
    [InlineData("'12'")]
    public async Task NoRoundKeepsFiguresThatAreNoObject(string figures)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(Cancel);

        Assert.Equal(1, await ExecuteAsync(connection, Row("2027-06-01", "'NotYet'", figures: "'{}'")));
        Assert.Equal(1, await ExecuteAsync(connection, Row("2027-06-02", "'NotYet'", figures: "NULL")));
        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, Row("2027-06-03", "'NotYet'", figures: figures)));

        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_segment_learning_round_figures"), (refusal.SqlState, refusal.ConstraintName));

        await transaction.RollbackAsync(Cancel);
    }

    [Fact(DisplayName = "the candidate's figures go back with the migration that kept them, leaving the rounds, and come forward again empty")]
    public async Task TheFiguresOfTheCandidateGoBackAndComeForwardAgain()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await KeptWithACandidateAsync(context);

        await migrator.MigrateAsync(BeforeTheFiguresOfTheirCandidate, Cancel);

        await using (NpgsqlConnection back = await OpenAsync(Scratch()))
        {
            Assert.Equal(
                "0",
                await ScalarAsync(back, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'segment_learning_round' AND column_name IN ('candidate_metrics', 'candidate_evidence')"));
            Assert.Equal("2026-09-02 3 Kept 1", await ScalarAsync(back, "SELECT concat_ws(' ', day::text, candidate, outcome, in_use_version) FROM segment_learning_round"));
        }

        await migrator.MigrateAsync(WhileTheyKeptACandidate, Cancel);

        await using (NpgsqlConnection forward = await OpenAsync(Scratch()))
        {
            Assert.Equal(
                "3 t",
                await ScalarAsync(forward, "SELECT concat_ws(' ', candidate, candidate_metrics IS NULL AND candidate_evidence IS NULL) FROM segment_learning_round"));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);
        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CD-004: one process holds the turn to take a round at a time, without waiting, until it lets go")]
    public async Task OneProcessHoldsTheTurnAtATime()
    {
        await using CarinaDbContext first = Context();
        await using CarinaDbContext second = Context();
        await using CarinaDbContext third = Context();

        IAsyncDisposable? held = await new SegmentLearningRoundRepository(first).HoldAsync(Cancel);
        IAsyncDisposable? meanwhile = await new SegmentLearningRoundRepository(second).HoldAsync(Cancel);
        await held!.DisposeAsync();
        await using IAsyncDisposable? after = await new SegmentLearningRoundRepository(third).HoldAsync(Cancel);

        Assert.NotNull(held);
        Assert.Null(meanwhile);
        Assert.NotNull(after);
    }

    [Fact(DisplayName = "the rounds go back with the migration that made them and come forward again empty")]
    public async Task TheRoundsGoBackAndComeForwardAgain()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);
        await new SegmentLearningRoundRepository(context).TakeAsync(Round(new DateTime(2026, 9, 2, 10, 30, 0, DateTimeKind.Utc), SegmentTrainingOutcome.Adopted), Cancel);

        await migrator.MigrateAsync(BeforeTheRounds, Cancel);

        await using (NpgsqlConnection back = await OpenAsync(Scratch()))
        {
            Assert.Equal("0", await ScalarAsync(back, "SELECT count(*) FROM pg_tables WHERE tablename = 'segment_learning_round'"));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using NpgsqlConnection forward = await OpenAsync(Scratch());
        Assert.Equal("0", await ScalarAsync(forward, "SELECT count(*) FROM segment_learning_round"));
        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "what became of the rounds goes back with the migration that kept it, leaving the rounds and their candidates, and comes forward again empty")]
    public async Task WhatBecameOfTheRoundsGoesBackAndComesForwardAgain()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        IMigrator migrator = await KeptWithACandidateAsync(context);

        await migrator.MigrateAsync(BeforeWhatBecameOfThem, Cancel);

        await using (NpgsqlConnection back = await OpenAsync(Scratch()))
        {
            Assert.Equal(
                "0",
                await ScalarAsync(back, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'segment_learning_round' AND column_name IN ('outcome', 'verdict', 'in_use_metrics')"));
            Assert.Equal("2026-09-02 3", await ScalarAsync(back, "SELECT concat_ws(' ', day::text, candidate) FROM segment_learning_round"));
        }

        await migrator.MigrateAsync(WhileTheyKeptACandidate, Cancel);

        await using (NpgsqlConnection forward = await OpenAsync(Scratch()))
        {
            Assert.Equal(
                "3 t",
                await ScalarAsync(forward, "SELECT concat_ws(' ', candidate, outcome IS NULL AND verdict IS NULL AND in_use_metrics IS NULL) FROM segment_learning_round"));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);
        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-CD-008: the number of the version a round measured comes forward as the one version in use when the round was taken, and is left empty when none or two were, when the round kept no figures, or when a version was rolled back from within the hour after it; going back drops it")]
    public async Task TheNumberOfTheVersionMeasuredComesForwardAsTheOneVersionInUse()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheVersionTheyMeasured, Cancel);

        await using (NpgsqlConnection before = await OpenAsync(Scratch()))
        {
            foreach (string sql in VersionsInUseOverTime)
            {
                await ScalarAsync(before, sql);
            }

            Assert.Equal(
                "0",
                await ScalarAsync(before, "SELECT count(*) FROM information_schema.columns WHERE table_name = 'segment_learning_round' AND column_name = 'in_use_version'"));
        }

        await migrator.MigrateAsync(WhileTheyKeptACandidate, Cancel);

        await using (NpgsqlConnection forward = await OpenAsync(Scratch()))
        {
            Assert.Equal(
                "- 1 - 3 - 2 - -",
                await ScalarAsync(forward, "SELECT string_agg(coalesce(in_use_version::text, '-'), ' ' ORDER BY day) FROM segment_learning_round"));
        }

        await migrator.MigrateAsync(BeforeTheVersionTheyMeasured, Cancel);

        await using (NpgsqlConnection back = await OpenAsync(Scratch()))
        {
            Assert.Equal(
                "0 8",
                await ScalarAsync(back, "SELECT concat_ws(' ', (SELECT count(*) FROM information_schema.columns WHERE table_name = 'segment_learning_round' AND column_name = 'in_use_version'), (SELECT count(*) FROM segment_learning_round))"));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);
        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static async Task<IMigrator> KeptWithACandidateAsync(CarinaDbContext context)
    {
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);
        await migrator.MigrateAsync(WhileTheyKeptACandidate, Cancel);
        await using NpgsqlConnection connection = await OpenAsync(Scratch());
        await ExecuteAsync(connection, KeptWithACandidate);

        return migrator;
    }

    private static SegmentLearningRound Round(DateTime at, SegmentTrainingOutcome outcome, LearningFigures? figures = null)
    {
        bool tried = outcome is SegmentTrainingOutcome.NotYet or SegmentTrainingOutcome.Adopted or SegmentTrainingOutcome.Unchanged or SegmentTrainingOutcome.WentBack;
        bool madeAVersion = outcome is SegmentTrainingOutcome.Adopted or SegmentTrainingOutcome.WentBack;

        return SegmentLearningRound.Rehydrate(SegmentLearningRound.DayOf(at), at, outcome, madeAVersion ? 4 : null, tried ? figures ?? Tried : null);
    }

    private static string Row(string day, string outcome = "'NothingNew'", string version = "NULL", string figures = "NULL")
        => $"INSERT INTO segment_learning_round (day, taken_at, outcome, version, figures) VALUES ('{day}', '{day}T00:00:00Z', {outcome}, {version}, {figures})";

    private static string Scratch()
    {
        string connection = Environment.GetEnvironmentVariable(CarinaDbContextFactory.ConnectionStringVariable)
                            ?? throw new InvalidOperationException($"{CarinaDbContextFactory.ConnectionStringVariable} names the database the tests make theirs beside.");

        return new NpgsqlConnectionStringBuilder(connection) { Database = ScratchDatabase }.ConnectionString;
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(Cancel);

        return connection;
    }

    private static NpgsqlConnection Joined(CarinaDbContext context) => (NpgsqlConnection)context.Database.GetDbConnection();

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand running = new(sql, connection);

        return await running.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<string> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand reading = new(sql, connection);

        return Convert.ToString(await reading.ExecuteScalarAsync(Cancel), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        return await ScalarAsync(connection, sql);
    }

    private CarinaDbContext Context() => CarinaDbContextFactory.Create(database.ConnectionString);

    private async Task<bool> TakenAsync(DateOnly day)
    {
        await using CarinaDbContext context = Context();

        return await new SegmentLearningRoundRepository(context).TakenAsync(day, Cancel);
    }

    private async Task<bool> TakeAsync(SegmentLearningRound round)
    {
        await using CarinaDbContext context = Context();

        return await new SegmentLearningRoundRepository(context).TakeAsync(round, Cancel);
    }
}

using System.Globalization;

using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Unit.Infra.Segments;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Segments;

[Trait("Category", "DbIntegration")]
public sealed class SegmentTrainingJobTests : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const string VersionsKept = "SELECT string_agg(concat_ws(':', number, coalesce(model ->> 'kinds', 'rules')), ' ' ORDER BY number) FROM segment_model_version";

    private const string RoundsKept = "SELECT string_agg(concat_ws(':', day, outcome, version), ' ' ORDER BY day) FROM segment_learning_round";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly MigratedRepositoryDatabase database;

    private readonly ServiceProvider container;

    private readonly HandTurnedClock clock = new(new DateTimeOffset(SegmentTrainingHarness.Start));

    private readonly HeldTrainer trainer = new();

    public SegmentTrainingJobTests(MigratedRepositoryDatabase database)
    {
        this.database = database;
        container = database.Infrastructure(services =>
        {
            services.AddSingleton<IBusynessReader>(new HeldBusyness(() => new Busyness(false, false, null)));
            services.AddSingleton<ISegmentTrainer>(trainer);
            services.AddSingleton<TimeProvider>(clock);
        });
    }

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<SkipEvent>().ExecuteDeleteAsync(Cancel);
        await context.Set<SegmentLearningRound>().ExecuteDeleteAsync(Cancel);
        await context.Set<SegmentModelVersion>().Where(version => version.Number > SegmentModelVersion.FirstNumber).ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "BR-CD-004, BR-CS-003: a round that adopts what it learned adds the version with its model and keeps the day with that version's number and the figures, and a second look on the same day does nothing")]
    public async Task ARoundThatAdoptsAddsTheVersionAndKeepsTheDay()
    {
        trainer.Questions = SegmentTrainingHarness.TeachingEnough;

        SegmentTrainingLook look = await Job().LookAsync(Cancel);
        SegmentTrainingLook again = await Job().LookAsync(Cancel);

        Assert.Equal((SegmentTrainingOutcome.Adopted, (int?)2), (look.Round?.Outcome, look.Round?.Version));
        Assert.Equal(new SegmentTrainingLook(null, null), again);
        Assert.Single(trainer.Asked);
        Assert.Equal("""1:rules 2:["Opening"]""", await ScalarAsync(VersionsKept));
        Assert.Equal("2026-11-02:Adopted:2", await ScalarAsync(RoundsKept));
        Assert.Equal(
            "t t t",
            await ScalarAsync(
                """
                SELECT concat_ws(' ',
                    made.made_at = '2026-11-01T18:30:00Z',
                    taken.taken_at = '2026-11-01T18:30:00Z',
                    taken.figures = '{"opening": {"right": 12, "series": 3, "rightShare": 1}, "ending": {"right": 6, "series": 2, "rightShare": 0.75}}'::jsonb)
                FROM segment_learning_round AS taken JOIN segment_model_version AS made ON made.number = taken.version
                """));
    }

    [Fact(DisplayName = "BR-CD-004, BR-CS-003: a round that finds the model kept right too seldom adds a version without a model after it, and keeps the day with that version's number and the figures")]
    public async Task ARoundThatGoesBackAddsAVersionWithoutAModel()
    {
        await AdoptTheDayBeforeAsync();
        trainer.Questions = SegmentTrainingHarness.TeachingTooLittle;

        SegmentTrainingLook look = await Job().LookAsync(Cancel);

        Assert.Equal((SegmentTrainingOutcome.WentBack, (int?)3), (look.Round?.Outcome, look.Round?.Version));
        Assert.Equal([false, true], trainer.Asked.Select(inUse => inUse is not null));
        Assert.Equal("""1:rules 2:["Opening"] 3:rules""", await ScalarAsync(VersionsKept));
        Assert.Equal("2026-11-02:Adopted:2 2026-11-03:WentBack:3", await ScalarAsync(RoundsKept));
        Assert.Equal(
            "t t t",
            await ScalarAsync(
                """
                SELECT concat_ws(' ',
                    made.made_at = '2026-11-02T18:30:00Z',
                    taken.taken_at = '2026-11-02T18:30:00Z',
                    taken.figures = '{"opening": {"right": 8, "series": 2, "rightShare": 1}, "ending": {"right": 3, "series": 1, "rightShare": 0.75}}'::jsonb)
                FROM segment_learning_round AS taken JOIN segment_model_version AS made ON made.number = taken.version
                WHERE taken.day = '2026-11-03'
                """));
    }

    [Fact(DisplayName = "BR-CD-004, BR-CS-003: a round that learns again what the model read back from the store answers adds no version")]
    public async Task ARoundThatLearnsTheSameAsTheModelKeptAddsNoVersion()
    {
        await AdoptTheDayBeforeAsync();

        await Job().LookAsync(Cancel);

        Assert.Equal("""1:rules 2:["Opening"]""", await ScalarAsync(VersionsKept));
        Assert.Equal("2026-11-02:Adopted:2 2026-11-03:Unchanged", await ScalarAsync(RoundsKept));
    }

    [Theory(DisplayName = "BR-CD-004, BR-CS-003: a round the store refuses to keep leaves no version behind, and the next look takes the round again and adds its version, given the next number")]
    [InlineData(SegmentTrainingOutcome.Adopted, 2)]
    [InlineData(SegmentTrainingOutcome.WentBack, 3)]
    public async Task ARoundThatCannotBeKeptLeavesNoVersion(SegmentTrainingOutcome outcome, int version)
    {
        trainer.Questions = SegmentTrainingHarness.TeachingEnough;

        if (outcome is SegmentTrainingOutcome.WentBack)
        {
            await AdoptTheDayBeforeAsync();
            trainer.Questions = SegmentTrainingHarness.TeachingTooLittle;
        }

        (string, string) before = (await ScalarAsync(VersionsKept), await ScalarAsync(RoundsKept));
        await RunAsync("ALTER TABLE segment_learning_round ADD CONSTRAINT ck_made_up_refusal CHECK (version IS NULL) NOT VALID");

        try
        {
            await Assert.ThrowsAsync<PostgresException>(() => Job().LookAsync(Cancel));
        }
        finally
        {
            await RunAsync("ALTER TABLE segment_learning_round DROP CONSTRAINT ck_made_up_refusal");
        }

        (string, string) refused = (await ScalarAsync(VersionsKept), await ScalarAsync(RoundsKept));
        SegmentTrainingLook again = await Job().LookAsync(Cancel);

        Assert.Equal(before, refused);
        Assert.Equal((outcome, (int?)version), (again.Round?.Outcome, again.Round?.Version));
    }

    [Fact(DisplayName = "BR-CD-004: with nothing learning reads changed in the store since the round before, the next day's round is still taken and ends with nothing new without learning")]
    public async Task ARoundOnUnchangedTablesFindsNothingNew()
    {
        await SkippedAsync();
        trainer.Questions = SegmentTrainingHarness.TeachingEnough;
        await Job().LookAsync(Cancel);
        clock.Turn(TimeSpan.FromDays(1));

        await Job().LookAsync(Cancel);

        Assert.Single(trainer.Asked);
        Assert.Equal("""1:rules 2:["Opening"]""", await ScalarAsync(VersionsKept));
        Assert.Equal("2026-11-02:Adopted:2 2026-11-03:NothingNew", await ScalarAsync(RoundsKept));
    }

    [Fact(DisplayName = "BR-CD-004: what changed in the store before a round that failed is still learned from the day after")]
    public async Task WhatChangedBeforeAFailedRoundIsStillLearnedFrom()
    {
        await AdoptTheDayBeforeAsync();
        trainer.Failure = new InvalidDataException("The learning data could not be read.");
        await Assert.ThrowsAsync<InvalidDataException>(() => Job().LookAsync(Cancel));
        trainer.Failure = null;
        clock.Turn(TimeSpan.FromDays(1));

        await Job().LookAsync(Cancel);

        Assert.Equal(3, trainer.Asked.Count);
        Assert.Equal("2026-11-02:Adopted:2 2026-11-03:Failed 2026-11-04:Unchanged", await ScalarAsync(RoundsKept));
    }

    [Fact(DisplayName = "BR-CD-004: a look made while a round is learning takes no round of its own")]
    public async Task ALookWhileARoundIsLearningTakesNoRound()
    {
        SegmentTrainingLook? meanwhile = null;
        trainer.WhileLearning = async () =>
        {
            trainer.WhileLearning = null;
            meanwhile = await Job().LookAsync(Cancel);
        };

        await Job().LookAsync(Cancel);

        Assert.Equal(new SegmentTrainingLook(null, null), meanwhile);
        Assert.Single(trainer.Asked);
        Assert.Equal("2026-11-02:NothingToLearnFrom", await ScalarAsync(RoundsKept));
    }

    private SegmentTrainingJob Job() => container.GetRequiredService<SegmentTrainingJob>();

    private async Task AdoptTheDayBeforeAsync()
    {
        trainer.Questions = SegmentTrainingHarness.TeachingEnough;
        await Job().LookAsync(Cancel);
        clock.Turn(TimeSpan.FromDays(1));
        await SkippedAsync();
    }

    private async Task SkippedAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        ViewerAction skip = new(clock.GetUtcNow().UtcDateTime, ViewerActionKind.Skipped, SegmentKind.Break, TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(690), SegmentModelVersion.FirstNumber);

        await scope.ServiceProvider.GetRequiredService<ISkipEventRepository>().TakeAsync(SkipEvent.Of(RecordingId.New(), skip), Cancel);
    }

    private async Task RunAsync(string sql)
    {
        await using NpgsqlConnection writing = await database.OpenAsync();
        await using NpgsqlCommand command = new(sql, writing);
        await command.ExecuteNonQueryAsync(Cancel);
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using NpgsqlConnection reading = await database.OpenAsync();
        await using NpgsqlCommand command = new(sql, reading);

        return Convert.ToString(await command.ExecuteScalarAsync(Cancel), CultureInfo.InvariantCulture) ?? string.Empty;
    }
}

using System.Data.Common;
using System.Globalization;

using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class SegmentModelVersionRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    private int installed;

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        installed = await Context(scope).Set<SegmentModelVersion>().MaxAsync(version => version.Number, Cancel);
    }

    public async Task DisposeAsync()
    {
        await using (AsyncServiceScope scope = container.CreateAsyncScope())
        {
            await Context(scope).Set<SkipEvent>().ExecuteDeleteAsync(Cancel);
            await Context(scope).Set<SegmentModelVersion>().Where(version => version.Number > installed).ExecuteDeleteAsync(Cancel);
        }

        await container.DisposeAsync();
    }

    [Fact(DisplayName = "BR-CS-003: a new install holds version 1 without a model and nothing else, and that version is in use")]
    public async Task ANewInstallHoldsVersionOneWithoutAModel()
    {
        SegmentModelVersion inUse = await InUseAsync();

        Assert.Equal((SegmentModelVersion.FirstNumber, null), (inUse.Number, inUse.Model));
        Assert.Equal("1:rules", await KeptAsync());
    }

    [Fact(DisplayName = "BR-CS-003: the version in use is the one of the highest number, whichever was made last")]
    public async Task TheVersionInUseIsTheHighestNumber()
    {
        await WriteAsync(SegmentModelVersion.Rehydrate(3, Noon));
        await WriteAsync(SegmentModelVersion.Rehydrate(2, Noon.AddDays(1), HandMadeModels.ForBothThemes));

        SegmentModelVersion inUse = await InUseAsync();

        Assert.Equal((3, Noon, null), (inUse.Number, inUse.MadeAt, inUse.Model));
    }

    [Fact(DisplayName = "BR-CS-003: a version added takes the number after the highest, also when numbers below it were never given, with a model or without one, and is the one in use from then on")]
    public async Task AVersionAddedTakesTheNextNumberAndIsInUse()
    {
        await WriteAsync(SegmentModelVersion.Rehydrate(4, Noon.AddDays(-1)));

        SegmentModelVersion learned = await AddAsync(HandMadeModels.ForBothThemes, Noon);
        SegmentModelVersion learnedInUse = await InUseAsync();
        SegmentModelVersion wentBack = await AddAsync(null, Noon.AddDays(1));
        SegmentModelVersion wentBackInUse = await InUseAsync();

        Assert.Equal((5, Noon, HandMadeModels.ForBothThemes), (learned.Number, learned.MadeAt, learned.Model));
        Assert.Equal((5, Noon), (learnedInUse.Number, learnedInUse.MadeAt));
        Assert.NotNull(learnedInUse.Model);
        Assert.Equal((6, Noon.AddDays(1), null), (wentBack.Number, wentBack.MadeAt, wentBack.Model));
        Assert.Equal((6, Noon.AddDays(1), null), (wentBackInUse.Number, wentBackInUse.MadeAt, wentBackInUse.Model));
        Assert.Equal("1:rules 4:rules 5:model 6:rules", await KeptAsync());
    }

    [Theory(DisplayName = "BR-CS-003: a model comes back from the store with the weight, the mean and the deviation of every clue, each kept under the clue's name, its intercept and the kinds it is adopted for")]
    [InlineData(SegmentKind.Opening, SegmentKind.Ending)]
    [InlineData(SegmentKind.Opening)]
    [InlineData(SegmentKind.Ending)]
    public async Task AModelComesBackAsItWasAdded(params SegmentKind[] kinds)
    {
        ThemeModel model = new(EachClue(clue => clue / 7d), -2.3, EachClue(clue => -clue / 3d), EachClue(clue => clue * 1.1));

        await AddAsync(new AdoptedModel(model, kinds), Noon);
        AdoptedModel? read = (await InUseAsync()).Model;

        Assert.NotNull(read);
        Assert.Equal(kinds, read.Kinds);
        Assert.Equal(model.Intercept, read.Model.Intercept);
        Assert.Equal(model.Weights, read.Model.Weights);
        Assert.Equal(model.Means, read.Model.Means);
        Assert.Equal(model.Deviations, read.Model.Deviations);
        Assert.Equal(
            Enum.GetNames<ThemeClue>(),
            (await ScalarAsync("SELECT string_agg(key, ' ' ORDER BY (value ->> 'weight')::double precision) FROM segment_model_version, jsonb_each(model -> 'clues') WHERE number = 2")).Split(' '));
    }

    [Fact(DisplayName = "BR-CD-029: the kinds a model ever answered for are those of every version kept, each once and the opening first, whichever is in use, and there are none before the first model")]
    public async Task TheKindsEverAnsweredForAreThoseOfEveryVersion()
    {
        Assert.Empty(await EverAnsweredForAsync());

        await AddAsync(HandMadeModels.Answering(2, SegmentKind.Ending), Noon);
        Assert.Equal([SegmentKind.Ending], await EverAnsweredForAsync());

        await AddAsync(HandMadeModels.ForBothThemes, Noon.AddDays(1));
        await AddAsync(HandMadeModels.Answering(2, SegmentKind.Ending), Noon.AddDays(2));
        await AddAsync(null, Noon.AddDays(3));
        Assert.Equal([SegmentKind.Opening, SegmentKind.Ending], await EverAnsweredForAsync());
    }

    [Fact(DisplayName = "BR-CS-003: a number is kept once a version was given it, and one never given is not")]
    public async Task ANumberIsKeptOnceAVersionWasGivenIt()
    {
        await AddAsync(HandMadeModels.ForBothThemes, Noon);

        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.True(await Versions(scope).IsKeptAsync(1, Cancel));
        Assert.True(await Versions(scope).IsKeptAsync(2, Cancel));
        Assert.False(await Versions(scope).IsKeptAsync(3, Cancel));
    }

    [Fact(DisplayName = "BR-CS-003: with no version kept there is none in use, and none is added")]
    public async Task WithNoVersionKeptNoneIsAdded()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await using IDbContextTransaction emptied = await Context(scope).Database.BeginTransactionAsync(Cancel);
        await Context(scope).Set<SegmentModelVersion>().ExecuteDeleteAsync(Cancel);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Versions(scope).AddAsync(null, Noon, Cancel));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Versions(scope).AddAsync(HandMadeModels.ForBothThemes, Noon, Cancel));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Versions(scope).InUseAsync(Cancel));
        Assert.False(await Context(scope).Set<SegmentModelVersion>().AnyAsync(Cancel));
    }

    [Fact(DisplayName = "BR-CS-003: a version whose transaction is rolled back is not kept, and the next one added takes its number")]
    public async Task AVersionRolledBackLeavesItsNumberToTheNext()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await using (IDbContextTransaction undone = await Context(scope).Database.BeginTransactionAsync(Cancel))
        {
            Assert.Equal(2, (await Versions(scope).AddAsync(HandMadeModels.ForBothThemes, Noon, Cancel)).Number);
            await undone.RollbackAsync(Cancel);
        }

        SegmentModelVersion next = await Versions(scope).AddAsync(null, Noon.AddDays(1), Cancel);

        Assert.Equal(2, next.Number);
        Assert.Equal("1:rules 2:rules", await KeptAsync());
    }

    [Fact(DisplayName = "BR-CS-003: a version a viewer's skip names stays when later ones are added, and the skip still names it")]
    public async Task VersionsNamedBySkipsStay()
    {
        RecordingId recording = RecordingId.New();
        await SkippedAsync(recording, Noon, 1);
        await AddAsync(HandMadeModels.ForBothThemes, Noon);
        await SkippedAsync(recording, Noon.AddHours(1), 2);

        await AddAsync(null, Noon.AddDays(1));
        await AddAsync(HandMadeModels.ForBothThemes, Noon.AddDays(2));

        Assert.Equal("1:rules 2:model 3:rules 4:model", await KeptAsync());
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        Assert.Equal([1, 2], (await Skips(scope).ListAsync([recording], Cancel)).Select(skip => skip.ModelVersion));
    }

    private static double[] EachClue(Func<int, double> of) => [.. Enumerable.Range(1, ThemeModel.Clues).Select(of)];

    private async Task<SegmentModelVersion> InUseAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Versions(scope).InUseAsync(Cancel);
    }

    private async Task<IReadOnlyList<SegmentKind>> EverAnsweredForAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Versions(scope).EverAnsweredForAsync(Cancel);
    }

    private async Task<SegmentModelVersion> AddAsync(AdoptedModel? model, DateTime madeAt)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Versions(scope).AddAsync(model, madeAt, Cancel);
    }

    private async Task WriteAsync(SegmentModelVersion version)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        Context(scope).Add(version);
        await Context(scope).SaveChangesAsync(Cancel);
    }

    private async Task SkippedAsync(RecordingId recording, DateTime at, int version)
    {
        ViewerAction skipped = new(at, ViewerActionKind.Skipped, SegmentKind.Break, TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(690), version);

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        Assert.True(await Skips(scope).TakeAsync(SkipEvent.Of(recording, skipped), Cancel));
    }

    private Task<string> KeptAsync()
        => ScalarAsync("SELECT string_agg(number || CASE WHEN model IS NULL THEN ':rules' ELSE ':model' END, ' ' ORDER BY number) FROM segment_model_version");

    private async Task<string> ScalarAsync(string sql)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Context(scope).Database.OpenConnectionAsync(Cancel);
        await using DbCommand command = Context(scope).Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;

        return Convert.ToString(await command.ExecuteScalarAsync(Cancel), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

    private static ISkipEventRepository Skips(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISkipEventRepository>();

    private static ISegmentModelVersionRepository Versions(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISegmentModelVersionRepository>();
}

using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class SegmentLearningRoundDomainServiceTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Night = new(2026, 11, 3, 18, 30, 0, DateTimeKind.Utc);

    private static readonly DateOnly Day = SegmentLearningRound.DayOf(Night);

    private static readonly LearningResult WentBack = LearningResult.Of([], SeriesLinks.None, HandMadeModels.ForBothThemes);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<SegmentLearningRound>().ExecuteDeleteAsync(Cancel);
        await context.Set<SegmentModelVersion>().Where(version => version.Number > SegmentModelVersion.FirstNumber).ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "BR-CS-003: a version is kept together with the round that made it, and one whose round is refused is not kept, its number going to the next")]
    public async Task AVersionIsKeptTogetherWithItsRound()
    {
        await EndAsync(Day, LearningResult.NothingNew);

        await Assert.ThrowsAsync<InvalidOperationException>(() => EndAsync(Day, WentBack));
        int afterTheRefusal = await InUseAsync();
        SegmentLearningRound next = await EndAsync(Day.AddDays(1), WentBack);

        Assert.Equal(SegmentModelVersion.FirstNumber, afterTheRefusal);
        Assert.Equal((2, 2), (next.Version, await InUseAsync()));
    }

    private async Task<SegmentLearningRound> EndAsync(DateOnly day, LearningResult result)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<SegmentLearningRoundDomainService>().EndAsync(day, Night.AddDays(day.DayNumber - Day.DayNumber), result, Cancel);
    }

    private async Task<int> InUseAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<ISegmentModelVersionRepository>().InUseAsync(Cancel)).Number;
    }
}

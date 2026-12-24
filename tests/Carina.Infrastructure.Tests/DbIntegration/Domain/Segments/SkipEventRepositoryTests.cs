using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using static Carina.Infrastructure.Tests.DbIntegration.Domain.Segments.ActionsLaidWithinAnHour;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class SkipEventRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => ClearAsync();

    public async Task DisposeAsync()
    {
        await ClearAsync();
        await container.DisposeAsync();
    }

    [Theory(DisplayName = "BR-CV-003: the store keeps a skip event exactly when the event says it is taken beside those its recording kept")]
    [MemberData(nameof(Arms), MemberType = typeof(ActionsLaidWithinAnHour))]
    public async Task TheStoreKeepsASkipWhenTheEventSaysSo(string arm, int withinTheHalfHour, double[] secondsFromTheNew)
    {
        RecordingId recording = RecordingId.New();
        DateTime[] laid = Laid(withinTheHalfHour, secondsFromTheNew);
        await LayAsync(container, "INSERT INTO segment_skip_event (recording_id, happened_at, event, kind, from_at, to_at) SELECT @recording, at, 'Skipped', 'Break', interval '915 seconds', interval '1002 seconds' FROM unnest(@laid) AS at", recording, laid);
        SkipEvent skip = SkipEvent.Of(recording, new ViewerAction(Noon, ViewerActionKind.Skipped, SegmentKind.Break, TimeSpan.FromSeconds(915), TimeSpan.FromSeconds(1002), null));

        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.True(skip.IsTakenBeside(laid) == await Skips(scope).TakeAsync(skip, CancellationToken.None), arm);
    }

    [Fact(DisplayName = "BR-CV-003: the arms reach both answers, so that agreeing is not agreeing on one")]
    public void TheArmsReachBothAnswers()
    {
        SkipEvent skip = SkipEvent.Of(RecordingId.New(), new ViewerAction(Noon, ViewerActionKind.Skipped, SegmentKind.Break, TimeSpan.FromSeconds(915), TimeSpan.FromSeconds(1002), null));
        bool[] answers = [.. Arms.Select(arm => skip.IsTakenBeside(Laid((int)arm[1], (double[])arm[2])))];

        Assert.Equal([true, false, false, true, true, true], answers);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<SkipEvent>().ExecuteDeleteAsync();
    }

    private static ISkipEventRepository Skips(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISkipEventRepository>();
}

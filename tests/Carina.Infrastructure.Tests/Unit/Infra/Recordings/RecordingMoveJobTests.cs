using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingMoveHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveJobTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly RecordingMoveHarness moving = new();

    private readonly RecordingAppEvents events = new();

    public void Dispose() => moving.Dispose();

    [Fact(DisplayName = "a round that moved a recording on tells the screens the recordings changed, and one that changed nothing tells them nothing")]
    public async Task ARoundThatChangedSomethingTellsTheScreens()
    {
        Recording recording = moving.Kept(Bulk);
        using RecordingMoveJob job = Job();

        await job.TickAsync(Cancel);

        Assert.Empty(events.Signalled);

        moving.Asked(recording, Shelf);
        await job.TickAsync(Cancel);

        Assert.Equal([AppEventName.Recordings.Value], events.Signalled);

        await job.TickAsync(Cancel);

        Assert.Single(events.Signalled);
    }

    [Fact(DisplayName = "the loop waits its first wait and then the wait between rounds on the clock it was given, and a round that throws does not end it")]
    public async Task TheLoopKeepsGoingOnItsClockAfterARoundThatThrows()
    {
        Recording recording = moving.Kept(Bulk);
        moving.Asked(recording, Shelf);
        moving.Recordings.RefusingToSave = new InvalidOperationException("The ledger is gone.");
        using RecordingMoveJob job = Job();
        using CancellationTokenSource stopping = new();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => moving.Clock.Pending == 1, "the loop never began its first wait");
        IReadOnlyList<TimeSpan> first = moving.Clock.Waiting;
        moving.Clock.Turn(RecordingMoveSettings.Default.BeforeFirstTick);
        await Eventually.Happens(() => moving.Driver.Copies.Count == 1 && moving.Clock.Pending == 1, "the first round never ran");
        IReadOnlyList<TimeSpan> between = moving.Clock.Waiting;
        moving.Driver.Places();
        moving.Clock.Turn(RecordingMoveSettings.Default.BetweenTicks);
        await Eventually.Happens(() => moving.Driver.Listings >= 2 && moving.Clock.Pending == 1, "the round that throws never ran");
        moving.Recordings.RefusingToSave = null;
        moving.Clock.Turn(RecordingMoveSettings.Default.BetweenTicks);
        await Eventually.Happens(() => moving.Driver.Listings >= 3, "the loop ended with the round that threw");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([RecordingMoveSettings.Default.BeforeFirstTick], first);
        Assert.Equal([RecordingMoveSettings.Default.BetweenTicks], between);
    }

    private RecordingMoveJob Job()
    {
        ServiceCollection services = new();

        services.AddScoped(_ => new RecordingMoveRound(
            moving.Moves,
            moving.Service,
            moving.Driver,
            moving.Recordings,
            moving.Reservations,
            moving.Encodes,
            moving.Sources,
            new DisksInSight(moving.Sight, moving.Mounted),
            moving.Checks,
            moving.Memory,
            RecordingMoveSettings.Default,
            moving.Clock,
            NullLogger<RecordingMoveRound>.Instance));

        return new RecordingMoveJob(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            RecordingMoveSettings.Default,
            events,
            moving.Clock,
            NullLogger<RecordingMoveJob>.Instance);
    }
}

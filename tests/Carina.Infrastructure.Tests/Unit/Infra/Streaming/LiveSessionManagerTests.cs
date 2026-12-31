using System.Reflection;
using System.Text;
using System.Threading.Channels;

using Carina.BroadcastTestSupport;
using Carina.Domain.Channels;
using Carina.Domain.Events;
using Carina.Domain.Streaming;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Streaming;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.DataBroadcast;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[Trait("Category", "Unit")]
public sealed class LiveSessionManagerTests
{
    private const int TheHoldOnTheSupply = 1;

    private const int MouthfulsPoured = 8;

    private const int MouthfulsThatOverfillTheReader = 128;

    private const int RoundsOfArrivingWhileLeaving = 2_000;

    private const long Second = CarouselBroadcast.Second;

    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan LongestRaise = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan BetweenHolds = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan HeldAhead = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan WaitForATunerToComeFree = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan SoonerThanATranscoderIsCutLooseFor = TimeSpan.FromSeconds(5);

    private static readonly byte[] Mouthful = new byte[64 * 1024];

    private static readonly byte[] Jpeg = [0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, 0xff, 0xd9];

    private static readonly LiveSessionKey EveryFrame = new(new NetworkId(32736), new ServiceId(1024), LiveProfile.Hd30);

    private static readonly LiveSessionKey EveryField = new(new NetworkId(32736), new ServiceId(1024), LiveProfile.Hd60);

    private static readonly LiveSessionKey TheSecondSound =
        new(new NetworkId(32736), new ServiceId(1024), LiveProfile.Hd30, SoundTrack.Secondary);

    private static readonly LiveSessionKey AnotherChannel = new(new NetworkId(32736), new ServiceId(1032), LiveProfile.Hd30);

    private static readonly LiveSessionKey InH265 =
        new(new NetworkId(32736), new ServiceId(1024), LiveProfile.Hd30, SoundTrack.Main, VideoCodec.H265);

    private static readonly LiveChannelKey Watched = new(new NetworkId(32736), new ServiceId(1024));

    private static readonly LiveSessionKey Sharper = new(new NetworkId(32736), new ServiceId(1024), LiveProfile.FullHd30);

    private static readonly CarouselModule Startup = new(
        0x0000,
        1,
        CarouselBroadcast.Resource("startup.bml", EntityWriter.BmlType, Encoding.ASCII.GetBytes("<bml/>")));

    private static readonly LiveSessionSettings Settings = new();

    private readonly HandTurnedClock clock = new();

    private readonly PipedSupply supply = new();

    private readonly TranscodeBudget budget = new(new TranscodeBudgetSettings { AtOnce = 4 });

    private readonly HeldTranscoders transcoders;

    private readonly SilentEvents events = new();

    private readonly RecordedWarnings warnings = new();

    private readonly LiveSessionManager manager;

    private readonly LiveSessionManager handing;

    private ILiveSessionLedger Ledger => manager;

    public LiveSessionManagerTests()
    {
        transcoders = new HeldTranscoders(budget);
        manager = Managing(budget, transcoders);
        handing = new LiveSessionManager(
            Settings,
            new LiveFanoutSettings(),
            new LiveTranscodeSettings(),
            supply,
            transcoders,
            clock,
            events,
            NullLogger<LiveSessionManager>.Instance);
    }

    [Fact]
    public async Task ASecondViewerWithTheSameKeyRidesTheTranscoderTheFirstOneRaised()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        await using ILiveViewing second = await Joined(EveryFrame);

        Assert.Equal(1, transcoders.Started);
        Assert.Equal(1, budget.Running);
        Assert.Equal(1, supply.Asked);
        Assert.Equal(2, manager.Viewers(EveryFrame));

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));

        LiveFrame[] toTheFirst = [await Next(first), await Next(first), await Next(first)];
        LiveFrame[] toTheSecond = [await Next(second), await Next(second), await Next(second)];

        Assert.Equal(
            [LiveChannel.CaptionHeader, LiveChannel.PictureHeader, LiveChannel.Picture],
            toTheFirst.Select(frame => frame.Channel));
        Assert.Equal(
            toTheFirst.Select(frame => frame.Payload.ToArray()),
            toTheSecond.Select(frame => frame.Payload.ToArray()));
    }

    [Fact]
    public async Task AKeyThatDiffersOnlyInFrameRateRaisesATranscoderOfItsOwn()
    {
        await using ILiveViewing frames = await Joined(EveryFrame);
        await using ILiveViewing fields = await Joined(EveryField);

        Assert.Equal(2, transcoders.Started);
        Assert.Equal(2, budget.Running);
        Assert.Equal([LiveProfile.Hd30, LiveProfile.Hd60], transcoders.Raised.Select(raised => raised.Profile));
        Assert.Equal(1, manager.Viewers(EveryFrame));
        Assert.Equal(1, manager.Viewers(EveryField));
    }

    [Fact(DisplayName = "a key that differs only in format raises a transcoder of its own, told the format, and one tuner serves both")]
    public async Task AKeyThatDiffersOnlyInFormatRaisesATranscoderOfItsOwn()
    {
        await using ILiveViewing h264 = await Joined(EveryFrame);
        await using ILiveViewing h265 = await Joined(InH265);
        await using ILiveViewing again = await Joined(InH265);

        Assert.Equal(2, transcoders.Started);
        Assert.Equal([VideoCodec.H264, VideoCodec.H265], transcoders.Raised.Select(raised => raised.Format));
        Assert.Equal(1, manager.Viewers(EveryFrame));
        Assert.Equal(2, manager.Viewers(InH265));
        Assert.Single(supply.Opened);
    }

    [Fact]
    public async Task EachTranscoderIsToldWhichServicesPictureAndSoundsToTake()
    {
        await using ILiveViewing one = await Joined(EveryFrame);
        await using ILiveViewing another = await Joined(AnotherChannel);

        Assert.Equal(
            [EveryFrame.Service, AnotherChannel.Service],
            transcoders.Raised.Select(raised => raised.Service));
    }

    [Fact]
    public async Task AnotherChannelInTheSameProfileIsAnotherSession()
    {
        await using ILiveViewing one = await Joined(EveryFrame);
        await using ILiveViewing another = await Joined(AnotherChannel);

        Assert.Equal(2, transcoders.Started);
        Assert.Equal(
            [(EveryFrame.Network, EveryFrame.Service), (AnotherChannel.Network, AnotherChannel.Service)],
            supply.Opened.Select(opened => (opened.Network, opened.Service)));
    }

    [Fact]
    public async Task TheLastViewerLeavingLeavesTheSessionStandingUntilTheLingerIsOver()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await viewing.DisposeAsync();

        clock.Turn(Linger - TimeSpan.FromMilliseconds(1));

        Assert.False(transcoders.Raised[0].Disposed);
        Assert.Equal(1, budget.Running);
        Assert.Equal([EveryFrame], manager.Keys);

        clock.Turn(TimeSpan.FromMilliseconds(1));

        await Eventually.Happens(
            () => budget.Running is 0 && supply.Opened[0].Disposed,
            "the seat comes back and the stream is let go once the linger is over");

        Assert.True(transcoders.Raised[0].Disposed);
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task AViewerBackWithinTheLingerRidesTheSameSessionAndPaysNoStart()
    {
        ILiveViewing gone = await Joined(EveryFrame);

        await gone.DisposeAsync();

        clock.Turn(Linger / 2);

        await using ILiveViewing back = await Joined(EveryFrame);

        clock.Turn(Linger * 3);

        Assert.Equal(1, transcoders.Started);
        Assert.False(transcoders.Raised[0].Disposed);
        Assert.Equal(1, budget.Running);
        Assert.Equal(TheHoldOnTheSupply, clock.Pending);
    }

    [Fact]
    public async Task OneViewerLeavingWhileAnotherStaysStartsNoLinger()
    {
        await using ILiveViewing staying = await Joined(EveryFrame);
        ILiveViewing leaving = await Joined(EveryFrame);

        await leaving.DisposeAsync();

        Assert.Equal(TheHoldOnTheSupply, clock.Pending);

        clock.Turn(Linger * 2);

        Assert.False(transcoders.Raised[0].Disposed);
        Assert.Equal(1, manager.Viewers(EveryFrame));
    }

    [Fact]
    public async Task AFullBudgetRefusesANewKeyWithTheCeilingAndLeavesNothingOfItBehind()
    {
        TranscodeBudget one = new(new TranscodeBudgetSettings { AtOnce = 1 });
        HeldTranscoders scarce = new(one);
        LiveSessionManager crowded = Managing(one, scarce);

        await using ILiveViewing first = Seated(await crowded.JoinAsync(EveryFrame, CancellationToken.None));

        LiveJoin refused = await crowded.JoinAsync(EveryField, CancellationToken.None);

        Assert.False(refused.Seated);
        Assert.Equal(LiveRefusal.TooManyAlready, refused.Refusal);
        Assert.Equal(new TranscodeCeiling(1, 1), refused.Ceiling);
        Assert.Equal(1, scarce.Started);
        Assert.Equal([EveryFrame], crowded.Keys);

        Assert.Equal(1, supply.Asked);
        Assert.False(supply.Opened[0].Disposed);
    }

    [Fact]
    public async Task BrPs001TwoProfilesOfOneChannelAreMadeFromOneReadingOfTheTuner()
    {
        await using ILiveViewing everyFrame = await Joined(EveryFrame);
        await using ILiveViewing everyField = await Joined(EveryField);

        Assert.Equal(2, transcoders.Started);
        Assert.Equal(1, supply.Asked);
    }

    [Fact]
    public async Task TwoSoundsOfOneChannelAreMadeFromOneReadingOfTheTuner()
    {
        await using ILiveViewing mainSound = await Joined(EveryFrame);
        await using ILiveViewing secondSound = await Joined(TheSecondSound);

        Assert.Equal(2, transcoders.Started);
        Assert.Equal(1, supply.Asked);
        Assert.Equal(
            [SoundPlacement.WholeStream(0), SoundPlacement.WholeStream(1)],
            transcoders.Raised.Select(raised => raised.Sound));
    }

    [Fact]
    public async Task TwoViewersAskingForTheSameSoundShareTheOneTranscoder()
    {
        await using ILiveViewing one = await Joined(TheSecondSound);
        await using ILiveViewing another = await Joined(TheSecondSound);

        Assert.Equal(1, transcoders.Started);
        Assert.Equal(2, manager.Viewers(TheSecondSound));
    }

    [Fact]
    public async Task BrPs001AProfileLeavingDoesNotTakeTheReadingAwayFromTheOneStillBeingWatched()
    {
        ILiveViewing leaving = await Joined(EveryFrame);
        await using ILiveViewing staying = await Joined(EveryField);

        await leaving.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => manager.Keys.Count is 1, "the profile that was left goes away");

        Assert.Equal([EveryField], manager.Keys);
        Assert.False(supply.Opened[0].Disposed, "the reading the remaining profile is made from is still open");
    }

    [Fact]
    public async Task BrPs001TheOneStillBeingWatchedKeepsGettingPicturesAfterTheOtherProfileIsGone()
    {
        ILiveViewing leaving = await Joined(EveryFrame);
        await using ILiveViewing staying = await Joined(EveryField);

        await leaving.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => manager.Keys.Count is 1, "the profile that was left goes away");

        await transcoders.Raised[1].WriteAsync(Fmp4.Header);
        await transcoders.Raised[1].WriteAsync(Fmp4.Fragment(1_000));

        LiveFrame[] carried = [await Next(staying), await Next(staying), await Next(staying)];

        Assert.Equal(
            [LiveChannel.CaptionHeader, LiveChannel.PictureHeader, LiveChannel.Picture],
            carried.Select(frame => frame.Channel));
    }

    [Fact]
    public async Task BrPs001TheLastProfileLeavingLetsTheReadingGo()
    {
        ILiveViewing only = await Joined(EveryFrame);

        await only.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the reading is let go when no profile is left");
    }

    [Fact]
    public async Task BrPs001AnotherChannelIsAnotherReadingHoweverTheProfilesLineUp()
    {
        await using ILiveViewing here = await Joined(EveryFrame);
        await using ILiveViewing elsewhere = await Joined(AnotherChannel);

        Assert.Equal(2, supply.Asked);
    }

    [Fact]
    public async Task AReachedChannelIsReadBeforeAnyViewerAsksForASessionOnIt()
    {
        using IDisposable reached = manager.Reach(new LiveChannelKey(EveryFrame.Network, EveryFrame.Service), null);

        await Eventually.Happens(() => supply.Asked is 1, "the reach opens the supply on its own");
        Assert.Equal(0, transcoders.Started);
    }

    [Fact]
    public async Task AReachNamingTheSupplyItReplacesHandsThatSupplyToTheOpeningOfTheReading()
    {
        SessionId left = SessionId.Parse("live-left");

        using IDisposable reached = manager.Reach(new LiveChannelKey(EveryFrame.Network, EveryFrame.Service), left);

        await Eventually.Happens(() => supply.Asked is 1, "the reach opens the supply on its own");
        Assert.Equal([left], supply.Replacing);
    }

    [Fact]
    public async Task AReachOnAChannelAlreadyBeingReadHandsTheSupplyItReplacesToNobody()
    {
        await using ILiveViewing watching = await Joined(EveryFrame);

        using IDisposable reached = manager.Reach(
            new LiveChannelKey(EveryFrame.Network, EveryFrame.Service),
            SessionId.Parse("live-left"));

        Assert.Equal(1, supply.Asked);
        Assert.Equal([null], supply.Replacing);
    }

    [Fact]
    public async Task AViewerOnAReachedChannelRidesTheReadingTheReachStarted()
    {
        IDisposable reached = manager.Reach(new LiveChannelKey(EveryFrame.Network, EveryFrame.Service), null);

        await using ILiveViewing viewing = await Joined(EveryFrame);
        reached.Dispose();
        clock.Turn(Linger);

        Assert.Equal(1, supply.Asked);
        Assert.False(supply.Opened[0].Disposed);
    }

    [Fact]
    public async Task AReachLetGoOfWithNoViewerLetsTheReadingGo()
    {
        IDisposable reached = manager.Reach(new LiveChannelKey(EveryFrame.Network, EveryFrame.Service), null);
        await Eventually.Happens(() => supply.Opened.Count is 1, "the reach opens the supply");

        reached.Dispose();
        reached.Dispose();

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the reading is let go once the reach is");
    }

    [Fact]
    public async Task ASupplyThatRefusesIsPassedOnAndRaisesNoTranscoder()
    {
        supply.Refusing = LiveRefusal.NoTunerFree;

        LiveJoin refused = await manager.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.Equal(LiveRefusal.NoTunerFree, refused.Refusal);
        Assert.Equal("held back for the test.", refused.Note);
        Assert.Equal(0, transcoders.Started);
        Assert.Equal(1, supply.Asked);
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task BrPs001AChannelChangeIsNotRefusedWhileTheOneLeftBehindIsStillLingering()
    {
        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = await Joined(EveryFrame);

        await watching.DisposeAsync();

        await using ILiveViewing next = await Joined(AnotherChannel);

        Assert.True(supply.Opened[0].Disposed);
        Assert.Equal([AnotherChannel], manager.Keys);
        Assert.Equal(3, supply.Asked);
        Assert.Equal(TheHoldOnTheSupply, clock.Pending);
    }

    [Fact]
    public async Task BrPs001ASessionBeingTornDownLetsTheTunerGoBeforeItsTranscoderHasFinished()
    {
        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = await Joined(EveryFrame);

        transcoders.Raised[0].OutputOutlivesIt = true;

        await watching.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(
            () => supply.Opened[0].Disposed && transcoders.Raised[0].Disposed && clock.Waiting.Contains(StopGrace),
            "the reading has let the tuner go while the teardown is still waiting out what the transcoder left behind");

        Assert.Empty(manager.Keys);

        await using ILiveViewing next = await Joined(AnotherChannel);

        Assert.Equal([AnotherChannel], manager.Keys);
        Assert.Equal(2, supply.Asked);
        Assert.Contains(StopGrace, clock.Waiting);

        clock.Turn(StopGrace);
    }

    [Fact]
    public async Task BrPs001AChannelChangeIsTriedAgainOnceTheTunerGivenUpIsLetGoAndNotOnceTheTranscoderHasFinished()
    {
        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        transcoders.Raised[0].OutputOutlivesIt = true;
        supply.Opened[0].HeldFromBeingLetGo = holding;

        await watching.DisposeAsync();

        Task<LiveJoin> joining = manager.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(
            () => transcoders.Raised[0].Disposed && clock.Waiting.Contains(StopGrace),
            "the session given up is waiting out what its transcoder left behind");

        Assert.False(joining.IsCompleted, "the other channel is not asked for again while the driver still holds the tuner");
        Assert.Equal(2, supply.Asked);

        holding.SetResult();

        await using ILiveViewing next = Seated(await joining.WaitAsync(Eventually.Patience));

        Assert.True(supply.Opened[0].Disposed);
        Assert.Equal([AnotherChannel], manager.Keys);
        Assert.Equal(3, supply.Asked);
        Assert.Contains(StopGrace, clock.Waiting);

        clock.Turn(StopGrace);
    }

    [Fact]
    public async Task BrPs001AChannelChangeRefusedForTheCeilingWhileTheTranscoderLeftBehindIsFinishingIsSeatedOnceItHasEnded()
    {
        TaskCompletionSource finishing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TranscodeBudget one = new(new TranscodeBudgetSettings { AtOnce = 1 });
        HeldTranscoders raising = new(one);
        await using LiveSessionManager full = Managing(one, raising);

        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = Seated(await full.JoinAsync(EveryFrame, CancellationToken.None));

        raising.Raised[0].FinishesWhen = finishing;

        await watching.DisposeAsync();

        Task<LiveJoin> joining = full.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(
            () => supply.Opened.Count is 2 && supply.Opened[1].Disposed,
            "the other channel was opened once the tuner came free and refused for want of a place in the budget");

        Assert.False(joining.IsCompleted, "the viewer waits for the transcoder left behind to end");
        Assert.Equal(1, one.Running);

        finishing.SetResult();

        await using ILiveViewing next = Seated(await joining.WaitAsync(Eventually.Patience));

        Assert.Equal([AnotherChannel], full.Keys);
        Assert.Equal(2, raising.Started);
        Assert.Equal(4, supply.Asked);
    }

    [Fact]
    public async Task BrPs001AChannelChangeRefusedForTheCeilingStaysRefusedWhenTheTranscoderLeftBehindOutlastsTheWait()
    {
        TaskCompletionSource finishing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TranscodeBudget one = new(new TranscodeBudgetSettings { AtOnce = 1 });
        HeldTranscoders raising = new(one);
        await using LiveSessionManager full = Managing(one, raising);

        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = Seated(await full.JoinAsync(EveryFrame, CancellationToken.None));

        raising.Raised[0].FinishesWhen = finishing;

        await watching.DisposeAsync();

        Task<LiveJoin> joining = full.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(
            () => supply.Opened.Count is 2 && supply.Opened[1].Disposed,
            "the other channel was refused for want of a place in the budget");

        clock.Turn(WaitForATunerToComeFree);

        LiveJoin refused = await joining.WaitAsync(Eventually.Patience);

        Assert.Equal(LiveRefusal.TooManyAlready, refused.Refusal);
        Assert.Equal(3, supply.Asked);

        finishing.SetResult();
    }

    [Fact]
    public async Task BrPs001AChannelChangeIsRefusedWhenTheTunerOnItsWayOutNeverComesFree()
    {
        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = await Joined(EveryFrame);

        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        supply.Opened[0].HeldFromBeingLetGo = holding;

        await watching.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(
            () => manager.Keys.Count is 0,
            "the session is out of the ledger while the reading behind it will not let the tuner go");

        Assert.False(supply.Opened[0].Disposed);

        Task<LiveJoin> joining = manager.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(() => supply.Asked is 2, "the viewer of the other channel reaches the supply");
        await Eventually.Happens(
            () =>
            {
                clock.Turn(WaitForATunerToComeFree);

                return joining.IsCompleted;
            },
            "the viewer is answered rather than left waiting on a tuner that never comes free");

        LiveJoin refused = await joining;

        Assert.Equal(LiveRefusal.NoTunerFree, refused.Refusal);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal(2, supply.Asked);

        holding.SetResult();
    }

    [Fact]
    public async Task BrPs001AChannelChangeRightAfterGivingUpOnAnOpeningWaitsForThatOpeningToLetTheTunerGo()
    {
        TaskCompletionSource lettingGo = await GivenUpOnWhileStillOpeningAsync();

        Task<LiveJoin> joining = manager.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(() => supply.GivenUpOn is 1, "the opening nobody waits for any more is given up on");

        lettingGo.SetResult();

        await using ILiveViewing next = Seated(await joining);

        Assert.Equal([AnotherChannel], manager.Keys);
        Assert.Equal(3, supply.Asked);
    }

    [Fact]
    public async Task BrPs001WhileAnOpeningGivenUpOnStillHoldsTheTunerTheOtherChannelIsNotAskedForAgain()
    {
        TaskCompletionSource lettingGo = await GivenUpOnWhileStillOpeningAsync();

        Task<LiveJoin> joining = manager.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(() => supply.GivenUpOn is 1, "the opening nobody waits for any more is given up on");
        await Eventually.Happens(
            () =>
            {
                clock.Turn(WaitForATunerToComeFree);

                return joining.IsCompleted;
            },
            "the viewer is answered once the wait for the tuner runs out");

        Assert.Equal(LiveRefusal.NoTunerFree, (await joining).Refusal);
        Assert.Equal(2, supply.Asked);

        lettingGo.SetResult();
    }

    [Fact]
    public async Task ASessionNobodyWatchesIsStoppedWithoutTheLingerWhenAChannelChangeLeavesIt()
    {
        ILiveViewing watching = await Joined(EveryFrame);

        await watching.DisposeAsync();

        await manager.StopIfNobodyIsWatchingAsync(EveryFrame, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.True(supply.Opened[0].Disposed);
        await Eventually.Happens(() => transcoders.Raised[0].Disposed, "the transcoder is let go after the reading");
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task StoppingTheSessionAChannelChangeLeavesHandsBackTheSupplyItsReadingLetGo()
    {
        ILiveViewing watching = await Joined(EveryFrame);

        await watching.DisposeAsync();

        SessionId? left = await manager.StopIfNobodyIsWatchingAsync(EveryFrame, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Equal(supply.Opened[0].Supply, left);
    }

    [Fact]
    public async Task StoppingTheSessionAChannelChangeLeavesWaitsUntilTheReadingHasLetTheTunerGo()
    {
        ILiveViewing watching = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        supply.Opened[0].HeldFromBeingLetGo = holding;

        await watching.DisposeAsync();

        Task stopping = manager.StopIfNobodyIsWatchingAsync(EveryFrame, CancellationToken.None);

        await Eventually.Happens(() => manager.Keys.Count is 0, "the session left has been given up");

        Assert.False(stopping.IsCompleted, "the reading is still holding the tuner");

        holding.SetResult();

        await stopping.WaitAsync(Eventually.Patience);

        Assert.True(supply.Opened[0].Disposed);
    }

    [Fact]
    public async Task StoppingTheSessionAChannelChangeLeavesGivesUpWaitingWhenItIsCancelled()
    {
        ILiveViewing watching = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource leaving = new();

        supply.Opened[0].HeldFromBeingLetGo = holding;

        await watching.DisposeAsync();

        Task stopping = manager.StopIfNobodyIsWatchingAsync(EveryFrame, leaving.Token);

        await leaving.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopping.WaitAsync(Eventually.Patience));

        holding.SetResult();
    }

    [Fact]
    public async Task ASessionSomebodyElseStillWatchesIsNotStoppedWhenAChannelChangeLeavesIt()
    {
        await using ILiveViewing staying = await Joined(EveryFrame);
        ILiveViewing leaving = await Joined(EveryFrame);

        await leaving.DisposeAsync();

        SessionId? left = await manager.StopIfNobodyIsWatchingAsync(EveryFrame, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Null(left);
        Assert.False(transcoders.Raised[0].Disposed);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal([EveryFrame], manager.Keys);
        Assert.Equal(1, manager.Viewers(EveryFrame));
    }

    [Fact]
    public async Task AChannelChangeLeavingOneProfileStopsItWithoutTakingTheReadingFromTheOtherProfile()
    {
        await using ILiveViewing staying = await Joined(EveryField);
        ILiveViewing leaving = await Joined(EveryFrame);

        await leaving.DisposeAsync();

        SessionId? left = await manager.StopIfNobodyIsWatchingAsync(EveryFrame, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Null(left);
        await Eventually.Happens(() => transcoders.Raised[1].Disposed, "the transcoder of the profile left is let go after the reading");
        Assert.False(transcoders.Raised[0].Disposed);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal([EveryField], manager.Keys);
    }

    [Fact]
    public async Task AChannelChangeLeavingASessionThatIsNotThereStopsNothing()
    {
        await using ILiveViewing watching = await Joined(EveryFrame);

        SessionId? left = await manager.StopIfNobodyIsWatchingAsync(AnotherChannel, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Null(left);
        Assert.False(transcoders.Raised[0].Disposed);
        Assert.Equal([EveryFrame], manager.Keys);
    }

    [Fact]
    public async Task ASessionAlreadyOnItsWayOutIsWaitedForUntilItHasLetTheTunerGo()
    {
        ILiveViewing watching = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        supply.Opened[0].HeldFromBeingLetGo = holding;

        await watching.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(() => manager.Keys.Count is 0, "the linger is over and the session is on its way out");

        Task stopping = manager.StopIfNobodyIsWatchingAsync(EveryFrame, CancellationToken.None);

        await Task.Delay(TimeSpan.FromMilliseconds(50));

        Assert.False(stopping.IsCompleted, "the reading on its way out still holds the tuner");

        holding.SetResult();

        await stopping.WaitAsync(Eventually.Patience);
    }

    [Fact]
    public async Task BrPs001AChannelSomebodyIsStillWatchingIsNotGivenUpAndTheOneAskingIsRefusedAtOnce()
    {
        supply.AsIfThereWereOneTuner = true;

        await using ILiveViewing watching = await Joined(EveryFrame);

        LiveJoin refused = await manager.JoinAsync(AnotherChannel, CancellationToken.None);

        Assert.Equal(LiveRefusal.NoTunerFree, refused.Refusal);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal([EveryFrame], manager.Keys);
        Assert.Equal(2, supply.Asked);
    }

    [Fact(DisplayName = "BR-PS-001: a profile that has left a channel somebody still watches through another profile does not make the one asking wait")]
    public async Task BrPs001AProfileThatLeftAChannelStillWatchedDoesNotMakeTheOneAskingWait()
    {
        supply.AsIfThereWereOneTuner = true;

        await using ILiveViewing watching = await Joined(EveryFrame);
        await (await Joined(EveryField)).DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(
            () => manager.Keys.Count is 1 && transcoders.Raised[1].Disposed,
            "the profile nobody watches has left the ledger and stopped its transcoder");

        LiveJoin refused = await manager.JoinAsync(AnotherChannel, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Equal(LiveRefusal.NoTunerFree, refused.Refusal);
        Assert.Equal([EveryFrame], manager.Keys);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal(2, supply.Asked);
    }

    [Fact(DisplayName = "BR-PS-001: giving up a profile nobody watches, on a channel somebody watches through another, frees no tuner and the one asking is refused without waiting")]
    public async Task BrPs001GivingUpAProfileOfAChannelStillWatchedFreesNoTunerAndTheOneAskingIsNotMadeToWait()
    {
        supply.AsIfThereWereOneTuner = true;

        await using ILiveViewing watching = await Joined(EveryFrame);
        await (await Joined(EveryField)).DisposeAsync();

        LiveJoin refused = await manager.JoinAsync(AnotherChannel, CancellationToken.None).WaitAsync(Eventually.Patience);

        Assert.Equal(LiveRefusal.NoTunerFree, refused.Refusal);
        Assert.Equal([EveryFrame], manager.Keys);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal(2, supply.Asked);
    }

    [Fact]
    public async Task BrPs001ATranscoderThatStopsTakingBytesDoesNotHoldUpTheOtherProfileOfTheChannel()
    {
        await using ILiveViewing stalled = await Joined(EveryFrame);
        await using ILiveViewing flowing = await Joined(EveryField);

        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        transcoders.Raised[0].TakesNothingUntil = holding;

        long poured = (long)Mouthful.Length * MouthfulsPoured;
        Task pouring = Pour(supply.Opened[0], MouthfulsPoured);

        await Sooner(
            () => transcoders.Raised[1].TakenIn >= poured,
            "the profile still taking bytes is fed everything while the other takes nothing");
        await pouring.WaitAsync(Eventually.Patience);

        Assert.Equal(0, transcoders.Raised[0].TakenIn);
        Assert.False(transcoders.Raised[0].InputClosed, "a transcoder is not cut loose before its patience is spent");

        holding.SetResult();

        await Eventually.Happens(
            () => transcoders.Raised[0].TakenIn >= poured,
            "the transcoder that took nothing for a while is handed what came in meanwhile");
    }

    [Fact]
    public async Task ATranscoderWhoseOldestUntakenBytesHaveWaitedPastItsPatienceIsCutLooseAndTheOtherGoesOn()
    {
        await using ILiveViewing stalled = await Joined(EveryFrame);
        await using ILiveViewing flowing = await Joined(EveryField);

        transcoders.Raised[0].TakesNothingUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(
            () => transcoders.Raised[1].TakenIn >= Mouthful.Length,
            "the first mouthful has been read off the channel");

        clock.Turn(new LiveSessionSettings().LongestWaitToBeFed);

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(
            () => transcoders.Raised[1].TakenIn >= Mouthful.Length * 2,
            "the second mouthful has been read off the channel");

        Assert.False(transcoders.Raised[0].InputClosed, "bytes that have waited exactly the patience are still waited for");

        clock.Turn(TimeSpan.FromMilliseconds(1));

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(
            () => transcoders.Raised[0].InputClosed,
            "the transcoder that has fallen behind is cut loose");
        await Eventually.Happens(
            () => transcoders.Raised[1].TakenIn >= Mouthful.Length * 3,
            "the other profile goes on being fed");
    }

    [Fact]
    public async Task ATranscoderCutLooseForFallingBehindLeavesItsSessionSayingSoRatherThanThatItWasLetGoOf()
    {
        await using ILiveViewing stalled = await Joined(EveryFrame);
        await using ILiveViewing flowing = await Joined(EveryField);

        transcoders.Raised[0].TakesNothingUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(
            () => transcoders.Raised[1].TakenIn >= Mouthful.Length,
            "the first mouthful has been read off the channel");

        clock.Turn(new LiveSessionSettings().LongestWaitToBeFed + TimeSpan.FromMilliseconds(1));

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(
            () => transcoders.Raised[0].InputClosed,
            "the transcoder that has fallen behind is cut loose");

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        transcoders.Raised[0].NoMore();

        await Drained(stalled);

        Assert.Equal(LiveSupplyEnd.TranscoderFellBehind, stalled.Ending!.Current!.Why);
        Assert.Null(flowing.Ending!.Current);
        Assert.Null(supply.Opened[0].Ending);
    }

    [Fact]
    public async Task ATranscoderHoldingMoreUntakenBytesThanItIsAllowedIsCutLooseAsHavingFallenBehind()
    {
        const int MouthfulsAllowed = 4;

        await using LiveSessionManager tight = new(
            new LiveSessionSettings(
                linger: Linger,
                longestRaise: LongestRaise,
                heldAhead: HeldAhead,
                betweenHolds: BetweenHolds,
                longestWaitForATunerToComeFree: WaitForATunerToComeFree,
                mostBytesWaitingToBeFed: (long)Mouthful.Length * MouthfulsAllowed),
            new LiveFanoutSettings(),
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            transcoders,
            clock,
            events,
            warnings);

        await using ILiveViewing stalled = Seated(await tight.JoinAsync(EveryFrame, CancellationToken.None));
        await using ILiveViewing flowing = Seated(await tight.JoinAsync(EveryField, CancellationToken.None));

        transcoders.Raised[0].TakesNothingUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Pour(supply.Opened[0], MouthfulsAllowed);
        await Eventually.Happens(
            () => transcoders.Raised[1].TakenIn >= (long)Mouthful.Length * MouthfulsAllowed,
            "as many bytes as the stalled transcoder is allowed have been read off the channel");

        Assert.False(transcoders.Raised[0].InputClosed, "bytes up to the limit are still held for the transcoder");

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(
            () => transcoders.Raised[0].InputClosed,
            "the transcoder holding more than it is allowed is cut loose");

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        transcoders.Raised[0].NoMore();

        await Drained(stalled);

        Assert.Equal(LiveSupplyEnd.TranscoderFellBehind, stalled.Ending!.Current!.Why);
        Assert.Null(flowing.Ending!.Current);
    }

    [Fact]
    public async Task ATeardownWaitsForTheWriteStillGoingIntoTheTranscoderBeforeTakingItDown()
    {
        ILiveViewing viewing = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        transcoders.Raised[0].TakesNothingUntil = holding;
        transcoders.Raised[0].TakesNoNoticeOfBeingCalledOff = true;

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(() => transcoders.Raised[0].Taking, "a write is going into the transcoder");

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(
            () => clock.Pending is TheHoldOnTheSupply + 1,
            "the teardown is waiting on the write, and for no longer than the stop grace");

        Assert.False(transcoders.Raised[0].Disposed, "a transcoder is not taken down while a write is still going into it");

        holding.SetResult();

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the teardown goes on once the write has ended");

        Assert.True(transcoders.Raised[0].Disposed);
        Assert.False(transcoders.Raised[0].DisposedWhileTaking);
    }

    [Fact]
    public async Task ATeardownStopsWaitingOnAWriteThatWillNotEndOnceTheStopGraceIsUp()
    {
        ILiveViewing viewing = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        transcoders.Raised[0].TakesNothingUntil = holding;
        transcoders.Raised[0].TakesNoNoticeOfBeingCalledOff = true;

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(() => transcoders.Raised[0].Taking, "a write is going into the transcoder");

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(
            () => clock.Pending is TheHoldOnTheSupply + 1,
            "the teardown is waiting on the write");

        Assert.False(transcoders.Raised[0].Disposed);

        clock.Turn(StopGrace);

        await Eventually.Happens(
            () => transcoders.Raised[0].Disposed,
            "the transcoder is taken down although the write into it never ended");

        holding.SetResult();
    }

    [Fact]
    public async Task AWriteGivenUpOnThatLaterFailsInAWayNobodyNamedIsLoggedRatherThanLeftUnobserved()
    {
        ILiveViewing viewing = await Joined(EveryFrame);
        TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        transcoders.Raised[0].TakesNothingUntil = holding;
        transcoders.Raised[0].TakesNoNoticeOfBeingCalledOff = true;

        await Pour(supply.Opened[0], 1);
        await Eventually.Happens(() => transcoders.Raised[0].Taking, "a write is going into the transcoder");

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => clock.Pending is TheHoldOnTheSupply + 1, "the teardown is waiting on the write");

        clock.Turn(StopGrace);

        await Eventually.Happens(() => transcoders.Raised[0].Disposed, "the teardown gave up on the write");

        NotSupportedException failure = new("the write failed in a way nobody named.");

        transcoders.Raised[0].FailingToTake = failure;
        holding.SetResult();

        await Eventually.Happens(
            () => warnings.Failures.Any(logged => ReferenceEquals(logged, failure)),
            "how the write that was given up on ended is logged");
    }

    [Fact]
    public async Task BrPs001AProfileAskedForAgainWhileTheOthersAreBeingGivenUpIsNotClosedUnderTheOneWhoAsked()
    {
        supply.AsIfThereWereOneTuner = true;

        HookedEvents hook = new();
        await using LiveSessionManager hooked = new(
            new LiveSessionSettings(
                linger: Linger,
                longestRaise: LongestRaise,
                heldAhead: HeldAhead,
                betweenHolds: BetweenHolds,
                longestWaitForATunerToComeFree: WaitForATunerToComeFree),
            new LiveFanoutSettings(),
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            transcoders,
            clock,
            hook,
            warnings);

        await Seated(await hooked.JoinAsync(EveryFrame, CancellationToken.None)).DisposeAsync();
        await Seated(await hooked.JoinAsync(EveryField, CancellationToken.None)).DisposeAsync();

        LiveSessionKey? askedAgain = null;
        Task<LiveJoin>? back = null;

        hook.Signalled = () =>
        {
            if (back is null && hooked.Keys.Count is 1)
            {
                askedAgain = hooked.Keys[0];
                back = hooked.JoinAsync(askedAgain, CancellationToken.None);
            }
        };

        Task<LiveJoin> asking = hooked.JoinAsync(AnotherChannel, CancellationToken.None);

        await Eventually.Happens(() => back is not null, "a profile is asked for again between the other being given up and it");

        await using ILiveViewing returned = Seated(await back!);

        Assert.Equal([askedAgain!], hooked.Keys);
        Assert.False(supply.Opened[0].Disposed, "the reading the returning viewer is watching through is still open");

        await Eventually.Happens(
            () =>
            {
                clock.Turn(WaitForATunerToComeFree);

                return asking.IsCompleted;
            },
            "the viewer of the other channel is refused, since somebody is watching the one tuner again");

        Assert.Equal(LiveRefusal.NoTunerFree, (await asking).Refusal);
        Assert.Equal([askedAgain!], hooked.Keys);
    }

    [Fact]
    public async Task BrPs001ATunerHeldBySomethingThatIsNotLiveIsRefusedAtOnceWithNothingGivenUp()
    {
        supply.AsIfThereWereOneTuner = true;

        await using ILiveViewing watching = await Joined(EveryFrame);

        supply.Refusing = LiveRefusal.NoTunerFree;

        LiveJoin refused = await manager.JoinAsync(AnotherChannel, CancellationToken.None);

        Assert.Equal(LiveRefusal.NoTunerFree, refused.Refusal);
        Assert.Equal("held back for the test.", refused.Note);
        Assert.False(supply.Opened[0].Disposed);
        Assert.Equal(2, supply.Asked);
    }

    [Fact]
    public async Task BrPs001TheLedgerShowsOnlyTheChannelLeftAfterTheOtherIsGivenUp()
    {
        supply.AsIfThereWereOneTuner = true;

        ILiveViewing watching = await Joined(EveryFrame);

        await watching.DisposeAsync();

        await using ILiveViewing next = await Joined(AnotherChannel);

        Assert.Equal([AnotherChannel], (await Ledger.RunningAsync(CancellationToken.None)).Select(view => view.Key));
        Assert.All(events.Signalled, name => Assert.Same(AppEventName.Live, name));
    }

    [Fact]
    public async Task BrPs001AViewerWaitingLongerThanTheLongestRaiseIsRefusedRatherThanLeftWaiting()
    {
        supply.HeldUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<LiveJoin> joining = manager.JoinAsync(EveryFrame, CancellationToken.None);

        await Eventually.Happens(() => supply.Asked is 1, "the viewer reaches the supply");

        clock.Turn(LongestRaise);

        LiveJoin refused = await joining;

        Assert.Equal(LiveRefusal.DriverUnavailable, refused.Refusal);
        Assert.Contains("no transport stream was opened", refused.Note, StringComparison.Ordinal);
        await Eventually.Happens(() => manager.Keys.Count is 0, "the session nothing came of is forgotten");

        supply.HeldUntil.SetResult();
    }

    [Fact]
    public async Task BrPs001AViewerWaitingOnATranscoderThatNeverStartsIsToldTheTunerWasSecured()
    {
        transcoders.HeldUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<LiveJoin> joining = manager.JoinAsync(EveryFrame, CancellationToken.None);

        await Eventually.Happens(() => supply.Opened.Count is 1, "the viewer secures the tuner");

        clock.Turn(LongestRaise);

        LiveJoin refused = await joining;

        Assert.Equal(LiveRefusal.TranscoderWouldNotStart, refused.Refusal);
        Assert.Contains("the tuner was secured", refused.Note, StringComparison.Ordinal);
        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go with the session nothing came of");

        Assert.Empty(manager.Keys);

        transcoders.HeldUntil.SetResult();
    }

    [Fact]
    public async Task BrPs001AViewerSeatedWellWithinTheLongestRaiseLeavesNoDeadlineBehind()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        Assert.Equal(TheHoldOnTheSupply, clock.Pending);
    }

    [Fact]
    public async Task ATeardownThatDrainsWhatTheTranscoderWroteLeavesNoDeadlineOnTheClock()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await viewing.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go once the linger is over");

        Assert.Equal(0, clock.Pending);
    }

    [Fact]
    public async Task ATranscoderThatWillNotStartIsPassedOnAndTheSupplyIsLetGo()
    {
        transcoders.Failing = TranscoderFault.ProgrammeMissing;

        LiveJoin refused = await manager.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.Equal(LiveRefusal.TranscoderWouldNotStart, refused.Refusal);
        Assert.Equal(0, budget.Running);
        Assert.Empty(manager.Keys);
        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go when nothing transcodes it");
    }

    [Fact]
    public async Task ASessionThatWasRefusedIsTriedAfreshByTheNextViewer()
    {
        supply.Refusing = LiveRefusal.NoTunerFree;

        Assert.Equal(LiveRefusal.NoTunerFree, (await manager.JoinAsync(EveryFrame, CancellationToken.None)).Refusal);

        supply.Refusing = null;

        await using ILiveViewing seated = await Joined(EveryFrame);

        Assert.Equal(2, supply.Asked);
        Assert.Equal(1, transcoders.Started);
    }

    [Fact]
    public async Task ViewersArrivingTogetherRaiseOneTranscoderBetweenThem()
    {
        const int arriving = 8;

        supply.HeldUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using Barrier together = new(arriving);

        Task<LiveJoin>[] joining =
        [
            .. Enumerable.Range(0, arriving).Select(_ => Task.Run(() =>
            {
                together.SignalAndWait();

                return manager.JoinAsync(EveryFrame, CancellationToken.None);
            })),
        ];

        await Eventually.Happens(() => supply.Asked >= 1, "the first arrival reaches the supply");

        supply.HeldUntil.SetResult();

        LiveJoin[] joined = await Task.WhenAll(joining);

        Assert.All(joined, join => Assert.True(join.Seated, join.Note));
        Assert.Equal(1, supply.Asked);
        Assert.Equal(1, transcoders.Started);
        Assert.Equal(1, budget.Running);
        Assert.Equal(arriving, manager.Viewers(EveryFrame));

        foreach (LiveJoin join in joined)
        {
            await join.Viewing!.DisposeAsync();
        }
    }

    [Fact]
    public async Task TheTranscoderEndingEndsTheSessionForItsViewersAndGivesTheSeatBack()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        transcoders.Raised[0].NoMore();

        Assert.Equal(LiveChannel.CaptionHeader, (await Next(viewing)).Channel);
        Assert.Equal(LiveChannel.PictureHeader, (await Next(viewing)).Channel);
        await viewing.Frames.Completion.WaitAsync(Eventually.Patience);
        await Eventually.Happens(
            () => budget.Running is 0 && supply.Opened[0].Disposed,
            "the seat comes back and the stream is let go when the transcoder ends");

        Assert.Empty(manager.Keys);

        await using ILiveViewing afresh = await Joined(EveryFrame);

        Assert.Equal(2, transcoders.Started);
    }

    [Fact]
    public async Task AJoinerThatGivesUpWhileTheSupplyIsStillOpeningLeavesNoSessionBehind()
    {
        supply.HeldUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using CancellationTokenSource givingUp = new();

        Task<LiveJoin> joining = manager.JoinAsync(EveryFrame, givingUp.Token);

        await Eventually.Happens(() => supply.Asked is 1, "the joiner reaches the supply");
        await givingUp.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => joining);

        clock.Turn(Linger);

        await Eventually.Happens(() => manager.Keys.Count is 0, "the session nobody waits for is forgotten");
        await Eventually.Happens(
            () => supply.GivenUpOn is 1,
            "the opening nobody waits for is given up on before the supply ever answers");

        supply.HeldUntil.SetResult();

        Assert.Equal(0, transcoders.Started);
        Assert.Empty(supply.Opened);
    }

    [Fact]
    public async Task TheSupplyIsLetGoEvenWhenTheStoppedTranscoderNoLongerHandsOutItsOutput()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        transcoders.Raised[0].NoMore();

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go after the transcoder ended on its own");

        Assert.Throws<ObjectDisposedException>(() => transcoders.Raised[0].Output);
        Assert.Empty(manager.Keys);

        await viewing.DisposeAsync();
    }

    [Fact]
    public async Task TheSupplyIsLetGoEvenWhenTheTranscoderWillNotStopCleanly()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        transcoders.Raised[0].FailingToStop = new InvalidOperationException("the transcoder would not stop.");

        await viewing.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go although the transcoder failed to stop");

        Assert.Equal(0, budget.Running);
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task AViewerBackWithinTheLingerWhoLeavesAgainLetsTheSupplyGoOnceAfterTheSecondLinger()
    {
        ILiveViewing gone = await Joined(EveryFrame);

        await gone.DisposeAsync();

        clock.Turn(Linger / 2);

        ILiveViewing back = await Joined(EveryFrame);

        clock.Turn(Linger);

        Assert.False(supply.Opened[0].Disposed);

        await back.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go once the second linger is over");

        clock.Turn(Linger * 2);

        await Eventually.Happens(
            () => clock.Pending is 0,
            "every alarm this clock was holding is let go once the supply is");

        Assert.Equal(1, supply.Asked);
        Assert.Equal(1, supply.Opened[0].TimesLetGo);
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task ASessionMarksItsOwnStartupAsTheTranscoderTheHeaderAndTheFirstPictureArrive()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        LiveStartup raised = viewing.Startup!.Current!;

        Assert.True(raised.Reached(LiveStartupSegment.TranscoderStarted));
        Assert.False(raised.Reached(LiveStartupSegment.InitReached));
        Assert.True(raised.InProgress);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await Next(viewing);
        await Next(viewing);
        await Eventually.Happens(
            () => viewing.Startup.Current!.Reached(LiveStartupSegment.InitReached),
            "the header reaching the fanout is marked");

        Assert.False(viewing.Startup.Current!.Reached(LiveStartupSegment.FirstPicture));

        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));
        await Next(viewing);
        await Eventually.Happens(
            () => !viewing.Startup.Current!.InProgress,
            "the first picture reaching the fanout ends the startup");

        LiveStartup done = viewing.Startup.Current!;

        Assert.True(done.At(LiveStartupSegment.TranscoderStarted) <= done.At(LiveStartupSegment.InitReached));
        Assert.True(done.At(LiveStartupSegment.InitReached) <= done.At(LiveStartupSegment.FirstPicture));
        Assert.True(done.Reached(LiveStartupSegment.TunerSecured));
        Assert.False(done.Reached(LiveStartupSegment.ChannelLocked));
    }

    [Fact]
    public async Task ASessionSaysOnceHowFarIntoItEachPartOfItsStartupWasReachedWhenItsFirstPictureArrives()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        HeldTranscoder raised = transcoders.Raised[0];

        await supply.Opened[0].WriteAsync(new byte[1_000]);
        await Eventually.Happens(
            () => viewing.Startup!.Current!.Reached(LiveStartupSegment.ChannelLocked),
            "the first bytes the driver sends reach the transcoder");
        raised.Probe();
        await raised.WriteAsync(Fmp4.Header);
        await Next(viewing);
        await Next(viewing);

        Assert.Empty(warnings.Startups);

        await raised.WriteAsync(Fmp4.Fragment(1_000));
        await Next(viewing);
        await raised.WriteAsync(Fmp4.Fragment(2_000));
        await Next(viewing);
        await Eventually.Happens(() => warnings.Startups.Count > 0, "the first picture is followed by the startup being told");

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Startups);
        LiveStartup done = viewing.Startup!.Current!;

        Assert.Equal(EveryFrame.ToString(), told["Key"]);
        Assert.Equal(Milliseconds(done.At(LiveStartupSegment.TunerSecured)), told["TunerSecuredMs"]);
        Assert.Equal(Milliseconds(done.At(LiveStartupSegment.ChannelLocked)), told["ChannelLockedMs"]);
        Assert.Equal(Milliseconds(done.At(LiveStartupSegment.TranscoderStarted)), told["TranscoderStartedMs"]);
        Assert.Equal(Milliseconds(done.At(LiveStartupSegment.InitReached)), told["FirstHeaderMs"]);
        Assert.Equal(Milliseconds(done.At(LiveStartupSegment.FirstPicture)), told["FirstFragmentMs"]);
        Assert.InRange(
            Assert.IsType<long>(told["InputProbedMs"]),
            Assert.IsType<long>(told["TranscoderStartedMs"]),
            Assert.IsType<long>(told["FirstFragmentMs"]));
        Assert.Equal(false, told["ProbedAgain"]);
    }

    [Fact]
    public async Task ASessionThatLookedFurtherIntoItsInputSaysSoWhenItTellsHowItStarted()
    {
        transcoders.FindsNothingOnABriefProbe = true;

        await using ILiveViewing viewing = await Joined(EveryFrame);

        await Eventually.Happens(() => transcoders.Started is 2, "a second transcoder is raised looking further");

        HeldTranscoder raised = transcoders.Raised[1];

        await raised.WriteAsync(Fmp4.Header);
        await raised.WriteAsync(Fmp4.Fragment(1_000));
        await raised.WriteAsync(Fmp4.Fragment(2_000));
        await Eventually.Happens(() => warnings.Startups.Count > 0, "the first picture is followed by the startup being told");

        Assert.Equal(true, Assert.Single(warnings.Startups)["ProbedAgain"]);
    }

    [Fact]
    public async Task TheStillOfTheFirstPictureReachesTheViewerAheadOfEveryHeaderWhenTheTranscoderMakesItFirst()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        HeldTranscoder raised = transcoders.Raised[0];

        raised.Show(LiveStill.Of(LivePts.Of(90_000UL), Jpeg));

        LiveFrame still = await Next(viewing);

        Assert.Equal(LiveChannel.Still, still.Channel);
        Assert.Equal(90_000UL, still.Pts.Value);
        Assert.Equal(Jpeg, still.Payload.ToArray());

        await raised.WriteAsync(Fmp4.Header);
        await raised.WriteAsync(Fmp4.Fragment(1_000));

        Assert.Equal(
            [LiveChannel.CaptionHeader, LiveChannel.PictureHeader, LiveChannel.Picture],
            [(await Next(viewing)).Channel, (await Next(viewing)).Channel, (await Next(viewing)).Channel]);
        Assert.Empty(warnings.StillsMissing);
    }

    [Fact]
    public async Task AViewerWhoJoinsBeforeThePictureMovesIsHandedTheStillAndOneWhoJoinsAfterIsNot()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        HeldTranscoder raised = transcoders.Raised[0];

        raised.Show(LiveStill.Of(LivePts.Of(90_000UL), Jpeg));
        await Next(first);

        await using ILiveViewing early = await Joined(EveryFrame);

        Assert.Equal(LiveChannel.Still, (await Next(early)).Channel);

        await raised.WriteAsync(Fmp4.Header);
        await raised.WriteAsync(Fmp4.Fragment(1_000));
        await Next(first);
        await Next(first);
        await Next(first);

        await using ILiveViewing late = await Joined(EveryFrame);

        LiveChannel[] handedLate = [(await Next(late)).Channel, (await Next(late)).Channel];

        Assert.DoesNotContain(LiveChannel.Still, handedLate);
    }

    [Fact]
    public async Task AStillMadeOnlyAfterThePictureMovedIsNotSentAndThatIsSaidOnce()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        HeldTranscoder raised = transcoders.Raised[0];

        await raised.WriteAsync(Fmp4.Header);
        await raised.WriteAsync(Fmp4.Fragment(1_000));
        await Next(viewing);
        await Next(viewing);
        await Next(viewing);

        raised.Show(LiveStill.Of(LivePts.Of(90_000UL), Jpeg));

        await Eventually.Happens(() => warnings.StillsMissing.Count > 0, "a still that came too late is said to have been left out");
        await raised.WriteAsync(Fmp4.Fragment(2_000));

        Assert.Equal(LiveChannel.Picture, (await Next(viewing)).Channel);
        Assert.Single(warnings.StillsMissing);
        Assert.Empty(warnings.Failures);
    }

    [Fact]
    public async Task ATranscoderThatWroteNoStillLeavesTheSessionAsItWasAndThatIsSaidOnce()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        HeldTranscoder raised = transcoders.Raised[0];

        raised.Show(LiveStill.Missing("the picture never came."));

        await Eventually.Happens(() => warnings.StillsMissing.Count > 0, "a still that was never made is said to be missing");

        await raised.WriteAsync(Fmp4.Header);
        await raised.WriteAsync(Fmp4.Fragment(1_000));

        Assert.Equal(
            [LiveChannel.CaptionHeader, LiveChannel.PictureHeader, LiveChannel.Picture],
            [(await Next(viewing)).Channel, (await Next(viewing)).Channel, (await Next(viewing)).Channel]);
        Assert.Equal(["the picture never came."], warnings.StillsMissing);
        Assert.Empty(warnings.Failures);
    }

    [Fact]
    public async Task ASessionSaysWhenItSentTheStillAlongsideHowFarIntoItItsFirstPictureArrived()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        HeldTranscoder raised = transcoders.Raised[0];

        raised.Show(LiveStill.Of(LivePts.Of(90_000UL), Jpeg));
        await Next(viewing);

        await raised.WriteAsync(Fmp4.Header);
        await raised.WriteAsync(Fmp4.Fragment(1_000));
        await Next(viewing);
        await Next(viewing);
        await Next(viewing);
        await Eventually.Happens(() => warnings.Startups.Count > 0, "the first picture is followed by the startup being told");

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Startups);

        Assert.InRange(
            Assert.IsType<long>(told["StillSentMs"]),
            Assert.IsType<long>(told["TranscoderStartedMs"]),
            Assert.IsType<long>(told["FirstHeaderMs"]));
    }

    [Fact]
    public async Task ASessionWhoseTranscoderNeverSaidItHadReadItsInputStillSaysHowItsStartupWent()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));
        await Next(viewing);
        await Next(viewing);
        await Next(viewing);
        await Eventually.Happens(() => warnings.Startups.Count > 0, "the first picture is followed by the startup being told");

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Startups);

        Assert.Null(told["InputProbedMs"]);
        Assert.Null(told["StillSentMs"]);
        Assert.Null(told["ChannelLockedMs"]);
        Assert.NotNull(told["FirstFragmentMs"]);
    }

    [Fact]
    public async Task ASessionMarksTheTunerSecuredWhenTheSupplyOpensAndTheChannelLockedWhenItsFirstBytesArrive()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        LiveStartup raised = viewing.Startup!.Current!;

        Assert.True(raised.Reached(LiveStartupSegment.TunerSecured));
        Assert.True(raised.At(LiveStartupSegment.TunerSecured) <= raised.At(LiveStartupSegment.TranscoderStarted));
        Assert.False(raised.Reached(LiveStartupSegment.ChannelLocked));

        await supply.Opened[0].WriteAsync(new byte[1_000]);
        await Eventually.Happens(
            () => viewing.Startup.Current!.Reached(LiveStartupSegment.ChannelLocked),
            "the first bytes from the supply mark the channel as locked");

        Assert.Null(viewing.Ending!.Current);
    }

    [Fact]
    public async Task ASupplyThatIsRefusedMarksNoSegmentAtAll()
    {
        supply.Refusing = LiveRefusal.WouldNotTune;

        await manager.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.Null(manager.Startup(EveryFrame));
    }

    [Fact]
    public async Task WhyTheSupplyEndedReachesEveryViewerBeforeTheirFramesEnd()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        await using ILiveViewing second = await Joined(EveryFrame);

        supply.Opened[0].Ending = LiveSupplyEnding.Of(LiveSupplyEnd.TakenForARecording, "a recording outranked it.");
        supply.Opened[0].NoMore();

        await Eventually.Happens(() => first.Ending!.Current is not null, "the ending is noted when the supply ends");

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        transcoders.Raised[0].NoMore();

        Assert.Equal(LiveChannel.CaptionHeader, (await Next(first)).Channel);
        Assert.Equal(LiveChannel.PictureHeader, (await Next(first)).Channel);
        Assert.Equal(LiveChannel.CaptionHeader, (await Next(second)).Channel);
        Assert.Equal(LiveChannel.PictureHeader, (await Next(second)).Channel);
        await first.Frames.Completion.WaitAsync(Eventually.Patience);
        await second.Frames.Completion.WaitAsync(Eventually.Patience);

        Assert.Same(first.Ending, second.Ending);
        Assert.Equal(LiveSupplyEnd.TakenForARecording, first.Ending!.Current!.Why);
        Assert.Equal("a recording outranked it.", first.Ending.Current.Note);
    }

    [Fact]
    public async Task ASupplyThatEndsWithoutAWordIsSaidToHaveBeenLost()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        supply.Opened[0].NoMore();

        await Eventually.Happens(() => viewing.Ending!.Current is not null, "the ending is noted when the supply ends");

        Assert.Equal(LiveSupplyEnd.DriverLost, viewing.Ending!.Current!.Why);
    }

    [Fact]
    public async Task ASessionTornDownByItsOwnLingerSaysItWasLetGoOf()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await viewing.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go once the linger is over");

        Assert.Equal(LiveSupplyEnd.LetGo, viewing.Ending!.Current!.Why);
    }

    [Fact]
    public async Task ATranscoderThatEndsWhileTheSupplyIsStillRunningLeavesTheSessionSayingItWasLetGoOf()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        transcoders.Raised[0].NoMore();

        await Drained(viewing);

        Assert.Null(supply.Opened[0].Ending);
        Assert.Equal(LiveSupplyEnd.LetGo, viewing.Ending!.Current!.Why);
    }

    [Fact]
    public async Task ATranscoderThatExitsOnItsOwnLeavesOneErrorWithItsExitCodeAndTheErrorLinesItKept()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        transcoders.Raised[0].Fail(134, "the first line it kept\nthe last line it kept");

        await Drained(viewing);
        await Told();

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Endings);

        Assert.Equal(EveryFrame.ToString(), told["Key"]);
        Assert.Equal(134, told["ExitCode"]);
        Assert.Equal("the first line it kept | the last line it kept", told["KeptErrorLines"]);
        Assert.Equal(false, told["FirstPictureShown"]);
        Assert.Null(told["FragmentFault"]);
        Assert.Equal(LogLevel.Error, Assert.Single(warnings.Saying("ended without being stopped")).Level);
    }

    [Fact]
    public async Task ASupplyThatEndsLeavesOneLineOfTheSessionSayingWhyAndHowTheTranscoderExited()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        supply.Opened[0].Ending = LiveSupplyEnding.Of(LiveSupplyEnd.TunerFailed, "the tuner stopped answering.");
        supply.Opened[0].NoMore();

        await Eventually.Happens(() => viewing.Ending!.Current is not null, "the ending is noted when the supply ends");

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));
        transcoders.Raised[0].NoMore();

        await Drained(viewing);
        await Told();

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Endings);

        Assert.Equal(0, told["ExitCode"]);
        Assert.Equal(LiveSupplyEnd.TunerFailed, told["SupplyEnding"]);
        Assert.Equal("the tuner stopped answering.", told["SupplyNote"]);
        Assert.Equal(true, told["FirstPictureShown"]);
        Assert.Equal("live-32736-1024", told["SessionId"]);
        Assert.Equal(LogLevel.Information, Assert.Single(warnings.Saying("ended without being stopped")).Level);

        await Eventually.Happens(() => warnings.Saying("ended as TunerFailed").Count > 0, "the reception says how it ended");

        WrittenLine received = Assert.Single(warnings.Saying("ended as TunerFailed"));

        Assert.Equal(LogLevel.Error, received.Level);
        Assert.StartsWith("Live reception of 32736:1024 ended as TunerFailed", received.Text, StringComparison.Ordinal);
        Assert.Equal("live-32736-1024", received.Only("SessionId"));
        Assert.Equal("the tuner stopped answering.", received.Value("SupplyNote"));
    }

    [Fact]
    public async Task OutputThatIsNoFragmentLeavesOneErrorNamingWhatWasWrongWithIt()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));

        await Assert.ThrowsAsync<LiveSourceBrokeException>(() => Drained(viewing));
        await Told();

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Endings);

        Assert.Equal(LiveFragmentFault.NotTheContainerItWasAskedFor, told["FragmentFault"]);
        Assert.Null(told["ExitCode"]);
        Assert.Equal(LogLevel.Error, Assert.Single(warnings.Saying("ended without being stopped")).Level);
    }

    [Fact]
    public async Task SessionsStoppedWithTheManagerLeaveNoWarningAboutHowTheyEnded()
    {
        await using ILiveViewing one = await Joined(EveryFrame);
        await using ILiveViewing another = await Joined(EveryField);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[1].WriteAsync(Fmp4.Header);
        await manager.DisposeAsync();

        Assert.Equal(0, budget.Running);
        Assert.Empty(warnings.Endings);
        Assert.Empty(warnings.At(LogLevel.Warning, LogLevel.Error, LogLevel.Critical));
    }

    [Fact]
    public async Task ATranscoderWhoseOutputOutlivesItDoesNotHoldTheTeardownPastTheStopGrace()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        transcoders.Raised[0].OutputOutlivesIt = true;

        await viewing.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(
            () => transcoders.Raised[0].Disposed && clock.Waiting.Contains(StopGrace),
            "the teardown is waiting out what the transcoder left behind");

        clock.Turn(StopGrace);

        await Eventually.Happens(
            () => clock.Pending is 0 && supply.Opened[0].Disposed,
            "the teardown is over although the output the transcoder left never ended");

        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task EveryViewerOfOneSessionReadsTheSameStartup()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        await using ILiveViewing second = await Joined(EveryFrame);
        await using ILiveViewing elsewhere = await Joined(EveryField);

        Assert.Same(first.Startup, second.Startup);
        Assert.NotSame(first.Startup, elsewhere.Startup);
    }

    [Fact]
    public async Task DisposingTheManagerTearsEverySessionDown()
    {
        await using ILiveViewing one = await Joined(EveryFrame);
        await using ILiveViewing another = await Joined(EveryField);

        await manager.DisposeAsync();

        Assert.Equal(0, budget.Running);
        Assert.All(transcoders.Raised, raised => Assert.True(raised.Disposed));
        Assert.All(supply.Opened, opened => Assert.True(opened.Disposed));
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task TheLedgerNamesEveryRunningSessionWithItsViewersItsStartupAndWhatItThrewAway()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        await using ILiveViewing second = await Joined(EveryFrame);
        await using ILiveViewing other = await Joined(AnotherChannel);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));
        await Eventually.Happens(
            () => manager.Startup(EveryFrame)?.Current is { InProgress: false },
            "the first picture ends the startup");

        LiveSessionView[] running =
        [
            .. (await Ledger.RunningAsync(CancellationToken.None))
                .OrderBy(view => view.Key.ToString(), StringComparer.Ordinal),
        ];

        Assert.Equal([EveryFrame, AnotherChannel], running.Select(view => view.Key));
        Assert.Equal([2, 1], running.Select(view => view.Viewers));
        Assert.False(running[0].Startup.InProgress);
        Assert.True(running[1].Startup.InProgress);
        Assert.Equal([0L, 0L], running.Select(view => view.Dropped));
    }

    [Fact]
    public async Task TheLedgerCountsWhatASlowViewerLost()
    {
        LiveSessionManager crowded = new(
            new LiveSessionSettings(linger: Linger, longestRaise: LongestRaise),
            new LiveFanoutSettings { LongestBacklog = 1 },
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            transcoders,
            clock,
            events,
            warnings);

        await using ILiveViewing slow = Seated(await crowded.JoinAsync(EveryFrame, CancellationToken.None));

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);

        for (int fragment = 1; fragment <= 4; fragment++)
        {
            await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(fragment * 1_000));
        }

        await Eventually.Happens(() => slow.Backlog.Dropped >= 2L, "pictures beyond the backlog are thrown away");

        Assert.Equal(
            slow.Backlog.Dropped,
            (await ((ILiveSessionLedger)crowded).RunningAsync(CancellationToken.None)).Single().Dropped);

        await crowded.DisposeAsync();
    }

    [Fact]
    public async Task BrPd007EveryTranscoderIsAskedToDrawTheCaptionsBesideThePictureItEncodes()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        await using ILiveViewing second = await Joined(EveryFrame);
        await using ILiveViewing fields = await Joined(EveryField);
        await using ILiveViewing other = await Joined(AnotherChannel);

        Assert.Equal(3, transcoders.Started);
        Assert.All(transcoders.Raised, raised => Assert.Equal(CaptionOutlet.Drawn, raised.Captioned));
        Assert.Equal(3, budget.Running);
    }

    [Fact]
    public async Task TheCaptionCanvasIsHandedToEveryViewerWithTheHeaders()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);

        LiveFrame[] handed = [await Next(viewing), await Next(viewing)];

        Assert.Equal([LiveChannel.PictureHeader, LiveChannel.CaptionHeader], handed.Select(frame => frame.Channel).Order());
        Assert.Equal(
            transcoders.Raised[0].Attributes.Size,
            LiveCaptions.CanvasOf(handed.Single(frame => frame.Channel is LiveChannel.CaptionHeader)));
    }

    [Fact]
    public async Task BrPd007WhatTheTranscoderDrawsReachesEveryViewerAndALateOneIsHandedWhatIsShowing()
    {
        await using ILiveViewing early = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);

        Assert.Equal(LiveChannel.CaptionHeader, (await Next(early)).Channel);
        Assert.Equal(LiveChannel.PictureHeader, (await Next(early)).Channel);

        LiveFrame shown = LiveCaptions.Shown(LivePts.Of(90_000UL), new CaptionPicture(1, 2, 3, 4, new byte[] { 0x89, 0x50 }));

        transcoders.Raised[0].Draw(shown);

        LiveFrame toEarly = await Next(early);

        Assert.Equal(LiveChannel.Caption, toEarly.Channel);
        Assert.Equal(shown.Payload.ToArray(), toEarly.Payload.ToArray());

        await using ILiveViewing late = await Joined(EveryFrame);

        LiveFrame[] toLate = [await Next(late), await Next(late), await Next(late)];

        Assert.Equal([LiveChannel.PictureHeader, LiveChannel.CaptionHeader, LiveChannel.Caption], toLate.Select(frame => frame.Channel));
        Assert.Equal(90_000UL, toLate[2].Pts.Value);

        transcoders.Raised[0].Draw(LiveCaptions.Cleared(LivePts.Of(180_000UL)));

        Assert.True(LiveCaptions.Clears(await Next(early)));
        Assert.True(LiveCaptions.Clears(await Next(late)));

        await using ILiveViewing later = await Joined(EveryFrame);

        Assert.Equal(LiveChannel.PictureHeader, (await Next(later)).Channel);
        Assert.Equal(LiveChannel.CaptionHeader, (await Next(later)).Channel);
        Assert.False(later.Frames.TryRead(out _));
    }

    [Fact]
    public async Task AServiceWithoutACaptionStreamIsTranscodedAgainWithoutCaptionsOnTheSameReadingOnceALongerLookFoundNoneEither()
    {
        transcoders.WithoutACaptionStream = true;

        await using ILiveViewing viewing = await Joined(EveryFrame);

        await Eventually.Happens(() => transcoders.Started is 3, "a third transcoder is raised without captions");

        Assert.Equal(
            [CaptionOutlet.Drawn, CaptionOutlet.Drawn, CaptionOutlet.None],
            transcoders.Raised.Select(raised => raised.Captioned));
        Assert.Equal(
            [LiveProbe.Brief, LiveProbe.Thorough, LiveProbe.Thorough],
            transcoders.Raised.Select(raised => raised.Probing));
        Assert.Equal(1, supply.Asked);
        Assert.True(transcoders.Raised[0].Disposed);
        Assert.True(transcoders.Raised[1].Disposed);
        Assert.Equal(1, budget.Running);

        await transcoders.Raised[2].WriteAsync(Fmp4.Header);
        await transcoders.Raised[2].WriteAsync(Fmp4.Fragment(1_000));

        Assert.Equal([LiveChannel.PictureHeader, LiveChannel.Picture], new[] { await Next(viewing), await Next(viewing) }.Select(frame => frame.Channel));
        Assert.Equal(1, manager.Viewers(EveryFrame));

        await using ILiveViewing fields = await Joined(EveryField);

        Assert.Equal(4, transcoders.Started);
        Assert.Equal(CaptionOutlet.None, transcoders.Raised[3].Captioned);
    }

    [Fact]
    public async Task ATranscoderThatFoundNothingOfTheServiceOnABriefLookIsRaisedOnceMoreLookingFurtherOnTheSameReading()
    {
        transcoders.FindsNothingOnABriefProbe = true;

        await using ILiveViewing viewing = await Joined(EveryFrame);

        await Eventually.Happens(() => transcoders.Started is 2, "a second transcoder is raised looking further");

        Assert.Equal([LiveProbe.Brief, LiveProbe.Thorough], transcoders.Raised.Select(raised => raised.Probing));
        Assert.Equal([CaptionOutlet.Drawn, CaptionOutlet.Drawn], transcoders.Raised.Select(raised => raised.Captioned));
        Assert.Equal(1, supply.Asked);
        Assert.True(transcoders.Raised[0].Disposed);
        Assert.Equal(1, budget.Running);

        await transcoders.Raised[1].WriteAsync(Fmp4.Header);
        await transcoders.Raised[1].WriteAsync(Fmp4.Fragment(1_000));

        LiveFrame[] handed = [await Next(viewing), await Next(viewing), await Next(viewing)];

        Assert.Equal(
            [LiveChannel.CaptionHeader, LiveChannel.PictureHeader, LiveChannel.Picture],
            handed.Select(frame => frame.Channel));

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.ProbedAgain);

        Assert.Equal(EveryFrame.ToString(), told["Key"]);
        Assert.Equal(FfmpegLiveInvocation.ProbedBytes(LiveProbe.Brief), told["ProbedBytes"]);
        Assert.Equal(FfmpegLiveInvocation.ProbedBytes(LiveProbe.Thorough), told["ProbedAgainBytes"]);
    }

    [Fact]
    public async Task ACaptionStreamABriefLookDidNotFindLeavesTheServiceWithCaptionsForTheNextSession()
    {
        transcoders.FindsNothingOnABriefProbe = true;

        await using ILiveViewing viewing = await Joined(EveryFrame);

        await Eventually.Happens(() => transcoders.Started is 2, "a second transcoder is raised looking further");

        await using ILiveViewing fields = await Joined(EveryField);

        Assert.Equal(CaptionOutlet.Drawn, transcoders.Raised[2].Captioned);
        Assert.Equal(LiveProbe.Brief, transcoders.Raised[2].Probing);
    }

    [Fact]
    public async Task ASessionThatJoinsAReadingAlreadyUnderWayLooksFurtherFromTheStartAndIsNotRaisedAgain()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await supply.Opened[0].WriteAsync(new byte[1_000]);
        await Eventually.Happens(() => transcoders.Raised[0].TakenIn > 0, "the reading has begun to flow");

        transcoders.FindsNothingOnABriefProbe = true;

        await using ILiveViewing fields = await Joined(EveryField);

        Assert.Equal(2, transcoders.Started);
        Assert.Equal([LiveProbe.Brief, LiveProbe.Thorough], transcoders.Raised.Select(raised => raised.Probing));
        Assert.Equal(1, supply.Asked);

        await transcoders.Raised[1].WriteAsync(Fmp4.Header);
        await transcoders.Raised[1].WriteAsync(Fmp4.Fragment(1_000));

        Assert.Equal(LiveChannel.CaptionHeader, (await Next(fields)).Channel);
        Assert.Equal(LiveChannel.PictureHeader, (await Next(fields)).Channel);
        Assert.Equal(2, transcoders.Started);
        Assert.Empty(warnings.ProbedAgain);
    }

    [Fact]
    public async Task ATranscoderThatFindsNothingEvenLookingFurtherIsNotRaisedAgainForThat()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        transcoders.FindsNothingOnAnyProbe = true;
        transcoders.Raised[0].RefuseForWantOfWhatTheServiceCarries();

        await Assert.ThrowsAsync<LiveSourceBrokeException>(() => viewing.Frames.Completion.WaitAsync(Eventually.Patience));

        Assert.Equal(
            [LiveProbe.Brief, LiveProbe.Thorough, LiveProbe.Thorough],
            transcoders.Raised.Select(raised => raised.Probing));
        Assert.Equal(
            [CaptionOutlet.Drawn, CaptionOutlet.Drawn, CaptionOutlet.None],
            transcoders.Raised.Select(raised => raised.Captioned));
        Assert.Single(warnings.ProbedAgain);
    }

    [Fact]
    public async Task ATranscoderThatEndsBeforeWritingForAnyOtherReasonIsNotStartedAgain()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        transcoders.Raised[0].NoMore();

        Assert.Equal(LiveChannel.CaptionHeader, (await Next(viewing)).Channel);
        await Assert.ThrowsAsync<LiveSourceBrokeException>(() => viewing.Frames.Completion.WaitAsync(Eventually.Patience));
        Assert.Equal(1, transcoders.Started);
    }

    [Fact]
    public async Task TheCaptionsEndingOnTheirOwnEndNothingElse()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        transcoders.Raised[0].NoMoreCaptions();

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));

        LiveFrame[] handed = [await Next(viewing), await Next(viewing), await Next(viewing)];

        Assert.Contains(LiveChannel.Picture, handed.Select(frame => frame.Channel));
        Assert.Equal(1, manager.Viewers(EveryFrame));
        Assert.False(viewing.Frames.Completion.IsCompleted);
    }

    [Fact]
    public async Task RaisingASessionSignalsLiveOnceHoweverManyViewersRideIt()
    {
        await using ILiveViewing first = await Joined(EveryFrame);
        await using ILiveViewing second = await Joined(EveryFrame);

        Assert.Equal([AppEventName.Live], events.Signalled);
    }

    [Fact]
    public async Task EverySessionRaisedIsSignalledAndNothingButLiveIsEverSignalled()
    {
        await using ILiveViewing one = await Joined(EveryFrame);
        await using ILiveViewing another = await Joined(AnotherChannel);

        Assert.Equal(2, events.Signalled.Count);
        Assert.All(events.Signalled, name => Assert.Same(AppEventName.Live, name));
    }

    [Fact]
    public async Task TheSessionGoingAwayAfterItsLingerSignalsLiveAgain()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await viewing.DisposeAsync();

        Assert.Equal([AppEventName.Live], events.Signalled);

        clock.Turn(Linger);

        await Eventually.Happens(() => events.Signalled.Count is 2, "the session being torn down is signalled");

        Assert.Empty(manager.Keys);
        Assert.All(events.Signalled, name => Assert.Same(AppEventName.Live, name));
    }

    [Fact]
    public async Task AViewerBackWithinTheLingerSignalsNothingBecauseTheSessionNeverWentAway()
    {
        ILiveViewing gone = await Joined(EveryFrame);

        await gone.DisposeAsync();

        clock.Turn(Linger / 2);

        await using ILiveViewing back = await Joined(EveryFrame);

        Assert.Equal([AppEventName.Live], events.Signalled);
    }

    [Fact]
    public async Task ASessionTheSupplyRefusesIsSignalledComingAndGoingSoAReaderSeesTheLedgerAsItWas()
    {
        supply.Refusing = LiveRefusal.NoTunerFree;

        await manager.JoinAsync(EveryFrame, CancellationToken.None);

        await Eventually.Happens(() => events.Signalled.Count is 2, "the refused session is signalled in and out");

        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task WhatTheDriverThrewAwayBeforeItReachedThisAppIsOnTheSession()
    {
        await using ILiveViewing watching = await Joined(EveryFrame);

        supply.DroppedOnTheWayIn[supply.Opened[0].Supply] = 5_318L;

        LiveSessionView running = (await Ledger.RunningAsync(CancellationToken.None)).Single();

        Assert.Equal(5_318L, running.ChunksDroppedSinceTheSupplyOpened);
        Assert.Equal(0L, running.Dropped);
    }

    [Fact]
    public async Task ASupplyTheDriverWillNotSpeakOfIsNotReportedAsHavingLostNothing()
    {
        await using ILiveViewing watching = await Joined(EveryFrame);

        supply.DriverCannotBeAsked = true;

        LiveSessionView running = (await Ledger.RunningAsync(CancellationToken.None)).Single();

        Assert.Null(running.ChunksDroppedSinceTheSupplyOpened);
    }

    [Fact]
    public async Task ASupplyThatHasLostNothingSaysSoAndIsNotLeftUnanswered()
    {
        await using ILiveViewing watching = await Joined(EveryFrame);

        supply.DroppedOnTheWayIn[supply.Opened[0].Supply] = 0L;

        LiveSessionView running = (await Ledger.RunningAsync(CancellationToken.None)).Single();

        Assert.Equal(0L, running.ChunksDroppedSinceTheSupplyOpened);
    }

    [Fact]
    public async Task EachViewerOfOneSessionIsAnsweredForApartAndNotOnlyAsATotal()
    {
        LiveSessionManager crowded = new(
            new LiveSessionSettings(linger: Linger, longestRaise: LongestRaise),
            new LiveFanoutSettings { LongestBacklog = 1 },
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            transcoders,
            clock,
            events,
            warnings);

        await using ILiveViewing slow = Seated(await crowded.JoinAsync(EveryFrame, CancellationToken.None));

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);

        for (int fragment = 1; fragment <= 4; fragment++)
        {
            await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(fragment * 1_000));
        }

        await Eventually.Happens(() => slow.Backlog.Dropped >= 2L, "pictures beyond the backlog are thrown away");

        await using ILiveViewing fresh = Seated(await crowded.JoinAsync(EveryFrame, CancellationToken.None));

        LiveSessionView running = (await ((ILiveSessionLedger)crowded).RunningAsync(CancellationToken.None)).Single();

        Assert.Equal(2, running.Viewers);
        Assert.Equal(2, running.Watching.Count);
        Assert.Equal(slow.Backlog.Dropped, running.Watching[0].Dropped);
        Assert.Equal(0L, running.Watching[1].Dropped);
        Assert.Equal(running.Dropped, running.Watching.Sum(viewer => viewer.Dropped));

        await crowded.DisposeAsync();
    }

    [Fact]
    public async Task TheLedgerIsEmptyWhileNothingIsBeingSentLive()
    {
        Assert.Empty(await Ledger.RunningAsync(CancellationToken.None));
    }

    [Fact]
    public void AViewerAsksTheManagerToJoinAKeyToHandAChannelOverToReachForOneOrToStopTheOneItLeftAndNothingElse()
    {
        MethodInfo[] asked =
        [
            .. typeof(LiveSessionManager)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName),
        ];

        Assert.Equal(
            ["DisposeAsync", "HandOverAsync", "JoinAsync", "Reach", "RunningAsync", "Startup", "StopIfNobodyIsWatchingAsync", "Viewers"],
            asked.Select(method => method.Name).Order());
        Assert.All(
            asked.SelectMany(method => method.GetParameters()),
            parameter => Assert.DoesNotContain(
                parameter.ParameterType,
                (Type[])[typeof(NetworkId), typeof(ServiceId), typeof(TuningParameters), typeof(LiveProfile)]));
        Assert.Equal(
            [
                nameof(ILiveSessionManager.HandOverAsync),
                nameof(ILiveSessionManager.JoinAsync),
                nameof(ILiveSessionManager.Reach),
                nameof(ILiveSessionManager.StopIfNobodyIsWatchingAsync),
            ],
            typeof(ILiveSessionManager).GetMethods().Select(method => method.Name).Order());
    }

    [Fact]
    public async Task AChannelSomebodyIsWatchingIsAskedToBeHeldOpenAgainAndAgain()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        clock.Turn(BetweenHolds);

        await Eventually.Happens(
            () => supply.Opened[0].HeldOpenUntil.Count is 1,
            "the supply is asked to be held open once the first interval is up");

        Assert.Equal(clock.GetUtcNow() + HeldAhead, supply.Opened[0].HeldOpenUntil[0]);

        clock.Turn(BetweenHolds);

        await Eventually.Happens(
            () => supply.Opened[0].HeldOpenUntil.Count is 2,
            "the supply goes on being asked for as long as it is watched");

        Assert.Equal(clock.GetUtcNow() + HeldAhead, supply.Opened[0].HeldOpenUntil[1]);
    }

    [Fact]
    public async Task AChannelIsNotAskedToBeHeldOpenBeforeTheFirstIntervalIsUp()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        clock.Turn(BetweenHolds - TimeSpan.FromSeconds(1));

        Assert.Empty(supply.Opened[0].HeldOpenUntil);
    }

    [Fact]
    public async Task AChannelNobodyIsWatchingAnyMoreIsNotAskedToBeHeldOpenAgain()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await viewing.DisposeAsync();

        clock.Turn(Linger);

        await Eventually.Happens(
            () => supply.Opened[0].Disposed,
            "the stream is let go once the linger is over");

        clock.Turn(BetweenHolds * 3);

        Assert.Empty(supply.Opened[0].HeldOpenUntil);
    }

    [Fact]
    public async Task ASupplyThatWillNotBeHeldOpenIsStillAskedTheNextTimeRoundAndKeepsPlaying()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        supply.Opened[0].RefusingToBeHeldOpen = true;

        clock.Turn(BetweenHolds);

        await Eventually.Happens(
            () => supply.Opened[0].HeldOpenUntil.Count is 1,
            "the supply is asked even though it will refuse");

        clock.Turn(BetweenHolds);

        await Eventually.Happens(
            () => supply.Opened[0].HeldOpenUntil.Count is 2,
            "a refusal is the supply's to remember, not something that stops the viewing");

        Assert.Equal(1, manager.Viewers(EveryFrame));
        Assert.False(transcoders.Raised[0].Disposed);
    }

    [Fact]
    public async Task TheChannelIsHandedOverAsItIsAndNoTranscoderIsRaised()
    {
        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await using ILiveHandedOver carrying = handed.Handed!;

        byte[] sent = AMouthful();

        await supply.Opened[0].WriteAsync(sent);

        Assert.Equal(sent, await ReadAsync(carrying.Bytes, sent.Length));
        Assert.Equal(0, transcoders.Started);
        Assert.Equal(0, budget.Running);
    }

    [Fact]
    public async Task AReaderRidesTheReadingAViewerRaisedAndNoSecondTunerIsAskedFor()
    {
        LiveJoin joined = await handing.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.True(joined.Seated, "a viewer is seated on the channel");

        await using ILiveViewing viewing = joined.Viewing!;

        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await using ILiveHandedOver carrying = handed.Handed!;

        Assert.Equal(1, supply.Asked);
        Assert.Single(supply.Opened);
        Assert.Equal(1, transcoders.Started);
        Assert.Equal(1, budget.Running);
    }

    [Fact]
    public async Task TheReadingIsLetGoOnceTheReaderHasStoppedAndNobodyElseIsBehindIt()
    {
        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await handed.Handed!.DisposeAsync();
        await Eventually.Happens(() => supply.Opened[0].Disposed, "the reading is let go");
    }

    [Fact]
    public async Task AChannelNoTunerWillReachIsRefusedAndNothingIsHandedOver()
    {
        supply.Refusing = LiveRefusal.NoTunerFree;

        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.Null(handed.Handed);
        Assert.Equal(LiveRefusal.NoTunerFree, handed.Refusal);
    }

    [Fact]
    public async Task ASeatThatRefusesAMouthfulInAWayNobodyNamedIsDroppedAndTheOthersGoOnBeingFed()
    {
        LiveJoin joined = await handing.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.True(joined.Seated, "a viewer is seated on the channel");

        await using ILiveViewing viewing = joined.Viewing!;

        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await using ILiveHandedOver carrying = handed.Handed!;

        transcoders.Raised[0].FailingToTake =
            new InvalidOperationException("writing to a writer that has already been completed.");

        byte[] sent = AMouthful();

        await supply.Opened[0].WriteAsync(sent);

        Assert.Equal(sent, await ReadAsync(carrying.Bytes, sent.Length));

        await handing.DisposeAsync();
    }

    [Fact]
    public async Task AReaderThatHasLetGoIsNotOfferedAnotherMouthfulAndTheReadingCarriesOn()
    {
        LiveJoin joined = await handing.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.True(joined.Seated, "a viewer is seated on the channel");

        await using ILiveViewing viewing = joined.Viewing!;

        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        ILiveHandedOver carrying = handed.Handed!;

        await carrying.DisposeAsync();

        byte[] sent = AMouthful();

        await supply.Opened[0].WriteAsync(sent);
        await Eventually.Happens(
            () => transcoders.Raised[0].TakenIn >= sent.Length,
            "the transcoding seat is fed after the reader has let go");

        Assert.Equal(0, carrying.ChunksDroppedSinceTheSupplyOpened);

        await handing.DisposeAsync();
    }

    [Fact]
    public async Task AReaderThatNeverReadsDropsWhatItCannotHoldAndNeverHoldsUpTheTranscodingSeat()
    {
        LiveJoin joined = await handing.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.True(joined.Seated, "a viewer is seated on the channel");

        await using ILiveViewing viewing = joined.Viewing!;

        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await using ILiveHandedOver carrying = handed.Handed!;

        byte[] sent = new byte[64 * 1024];
        long poured = (long)sent.Length * MouthfulsThatOverfillTheReader;
        Task pouring = Task.Run(async () =>
        {
            for (int at = 0; at < MouthfulsThatOverfillTheReader; at++)
            {
                await supply.Opened[0].WriteAsync(sent);
            }
        });

        await Sooner(
            () => transcoders.Raised[0].TakenIn >= poured,
            "the transcoding seat is fed everything while the reader takes nothing");
        await pouring.WaitAsync(Eventually.Patience);

        Assert.True(
            carrying.ChunksDroppedSinceTheSupplyOpened > 0,
            "a reader that takes nothing has what it cannot hold dropped and counted");
        Assert.NotEmpty(await ReadAsync(carrying.Bytes, sent.Length));

        await handing.DisposeAsync();
    }

    [Fact]
    public async Task NothingIsSaidToHaveReachedTheReaderUntilTheFirstMouthfulHas()
    {
        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await using ILiveHandedOver carrying = handed.Handed!;

        Task<bool> reaching = carrying.ReachedAsync(CancellationToken.None).AsTask();

        Assert.False(reaching.IsCompleted, "nothing has come from the channel yet");

        await supply.Opened[0].WriteAsync(AMouthful());

        Assert.True(await reaching.WaitAsync(Eventually.Patience));
    }

    [Fact]
    public async Task AChannelThatSaysNothingWithinTheLongestRaiseNeverReachesTheReader()
    {
        LiveHandover handed = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(handed.Handed);

        await using ILiveHandedOver carrying = handed.Handed!;

        Task<bool> reaching = carrying.ReachedAsync(CancellationToken.None).AsTask();

        clock.Turn(Settings.LongestRaise);

        Assert.False(await reaching.WaitAsync(Eventually.Patience));
    }

    [Fact]
    public async Task AReaderIsNeverSeatedOnAReadingWhoseCarryingHasAlreadyEnded()
    {
        LiveHandover first = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.NotNull(first.Handed);

        supply.Opened[0].NoMore();

        await Eventually.Happens(
            () => supply.Opened[0].Disposed,
            "the reading lets the supply go once its carrying has ended");

        LiveHandover second = await handing.HandOverAsync(Watched, CancellationToken.None);

        Assert.Equal(2, supply.Asked);

        await first.Handed!.DisposeAsync();

        if (second.Handed is { } more)
        {
            await more.DisposeAsync();
        }
    }

    [Fact(DisplayName = "a reader handed the channel while the last reader before it is leaving is never left on a reading that is being let go")]
    public async Task AReaderArrivingAsTheLastOneLeavesIsNeverLeftOnAReadingBeingLetGo()
    {
        for (int round = 0; round < RoundsOfArrivingWhileLeaving; round++)
        {
            LiveHandover first = await handing.HandOverAsync(Watched, CancellationToken.None);
            int spins = round % 64;

            Task leaving = Task.Run(async () => await first.Handed!.DisposeAsync());
            Task<LiveHandover> arriving = Task.Run(() =>
            {
                Thread.SpinWait(spins * 16);

                return handing.HandOverAsync(Watched, CancellationToken.None);
            });

            await leaving;

            await using ILiveHandedOver arrived = (await arriving).Handed!;

            int askedByNow = supply.Asked;

            await using ILiveHandedOver next = (await handing.HandOverAsync(Watched, CancellationToken.None)).Handed!;

            Assert.Equal(askedByNow, supply.Asked);
        }
    }

    [Fact(DisplayName = "BR-BD-004: two profiles of one channel are both handed the data broadcast read once from the one reading")]
    public async Task TwoProfilesOfOneChannelAreHandedTheOneDataBroadcast()
    {
        await using DataBroadcastRig rig = new(supply, budget, events);
        await using ILiveViewing frames = await rig.Joined(EveryFrame);
        await using ILiveViewing fields = await rig.Joined(EveryField);

        await supply.Opened[0].WriteAsync(new CarouselBroadcast().Associated().Mapped().At(Second).Listed(1, Startup).Delivered(Startup).Bytes);

        LiveFrame[] toFrames = [await Next(frames), await Next(frames), await Next(frames)];
        LiveFrame[] toFields = [await Next(fields), await Next(fields), await Next(fields)];

        Assert.Single(supply.Opened);
        Assert.All(toFrames, frame => Assert.Equal(LiveChannel.DataBroadcast, frame.Channel));
        Assert.Equal(
            [DataBroadcastFrames.CatalogKind, DataBroadcastFrames.CatalogKind, DataBroadcastFrames.ModuleKind],
            toFrames.Select(SideChannelReading.KindOf));
        Assert.Equal(toFrames, toFields);
    }

    [Fact(DisplayName = "BR-BD-004: a viewer joining while the channel is watched is handed the catalog and every module before anything else")]
    public async Task AViewerJoiningLaterIsHandedTheCatalogAndEveryModuleFirst()
    {
        await using DataBroadcastRig rig = new(supply, budget, events);
        await using ILiveViewing first = await rig.Joined(EveryFrame);
        await supply.Opened[0].WriteAsync(new CarouselBroadcast().Associated().Mapped().At(Second).Listed(1, Startup).Delivered(Startup).Bytes);
        await Reached(first, DataBroadcastFrames.ModuleKind);

        await using ILiveViewing late = await rig.Joined(EveryFrame);
        await using ILiveViewing anotherProfile = await rig.Joined(EveryField);

        LiveFrame[] toTheLate = [await Next(late), await Next(late)];
        LiveFrame[] toAnotherProfile = [await Next(anotherProfile), await Next(anotherProfile)];

        Assert.Equal([DataBroadcastFrames.CatalogKind, DataBroadcastFrames.ModuleKind], toTheLate.Select(SideChannelReading.KindOf));
        Assert.Equal(toTheLate, toAnotherProfile);
    }

    [Fact(DisplayName = "BR-BD-004: a service with no data broadcast hands its viewers word that there is none")]
    public async Task AServiceWithNoDataBroadcastHandsItsViewersWordThatThereIsNone()
    {
        await using DataBroadcastRig rig = new(supply, budget, events);
        await using ILiveViewing viewing = await rig.Joined(EveryFrame);

        await supply.Opened[0].WriteAsync(new CarouselBroadcast().Associated().Mapped(carrying: false).At(Second).Bytes);

        LiveFrame frame = await Next(viewing);
        Assert.Equal(LiveChannel.DataBroadcast, frame.Channel);
        Assert.Equal([DataBroadcastFrames.AbsentKind], frame.Payload.ToArray());
    }

    [Fact(DisplayName = "BR-BD-004: a data broadcast that stops reading tells its viewers there is none, and the next session of the channel reads it afresh")]
    public async Task ADataBroadcastThatStopsSaysSoAndTheNextSessionReadsItAfresh()
    {
        await using DataBroadcastRig rig = new(supply, budget, events);
        const long Largest = 16 * 1024 * 1024;
        await using ILiveViewing first = await rig.Joined(EveryFrame);
        await supply.Opened[0].WriteAsync(new CarouselBroadcast()
            .Associated()
            .Mapped()
            .At(Second)
            .Sections(
                CarouselBroadcast.CarouselPid,
                new DiiWriter { Modules = [.. Enumerable.Range(0, 5).Select(id => DiiModule.Of(id, Largest, 1))] }.ToSection().ToBytes())
            .Bytes);

        await Reached(first, DataBroadcastFrames.AbsentKind);

        await using ILiveViewing next = await rig.Joined(EveryField);
        await supply.Opened[0].WriteAsync(new CarouselBroadcast().Associated().Mapped(version: 1).At(2 * Second).Listed(1, Startup).Delivered(Startup).Bytes);

        LiveFrame[] afresh = [await Next(next), await Next(next), await Next(next)];

        Assert.Equal(
            [DataBroadcastFrames.CatalogKind, DataBroadcastFrames.CatalogKind, DataBroadcastFrames.ModuleKind],
            afresh.Select(SideChannelReading.KindOf));
        Assert.Single(supply.Opened);
        Assert.Equal(1, rig.Logger.Refused);
    }

    [Fact(DisplayName = "BR-BD-004: a viewer joining before the reading has heard that its data broadcast stopped raises another with a seat of its own, the stopped one's seat is let go of once, and the word arriving late changes nothing")]
    public async Task AViewerJoiningBeforeTheStopIsHeardRaisesAnother()
    {
        await using DataBroadcastRig rig = new(supply, budget, events);
        const long Largest = 16 * 1024 * 1024;
        await using ILiveViewing first = await rig.Joined(EveryFrame);
        rig.Logger.HoldTheWordThatReadingStopped();
        await supply.Opened[0].WriteAsync(new CarouselBroadcast()
            .Associated()
            .Mapped()
            .At(Second)
            .Sections(
                CarouselBroadcast.CarouselPid,
                new DiiWriter { Modules = [.. Enumerable.Range(0, 5).Select(id => DiiModule.Of(id, Largest, 1))] }.ToSection().ToBytes())
            .Bytes);
        await rig.Logger.Holding.WaitAsync(Eventually.Patience);

        await using ILiveViewing next = await rig.Joined(EveryField);
        await supply.Opened[0].WriteAsync(new CarouselBroadcast().Associated().Mapped(version: 1).At(2 * Second).Listed(1, Startup).Delivered(Startup).Bytes);
        LiveFrame[] afresh = [await Next(next), await Next(next), await Next(next)];
        int endedWhileHeld = rig.Logger.Ended;

        rig.Logger.Release();
        await rig.Logger.FirstEnded.WaitAsync(Eventually.Patience);
        await using ILiveViewing sharper = await rig.Joined(Sharper);
        LiveFrame[] standing = [await Next(sharper), await Next(sharper)];

        Assert.Equal(
            [DataBroadcastFrames.CatalogKind, DataBroadcastFrames.CatalogKind, DataBroadcastFrames.ModuleKind],
            afresh.Select(SideChannelReading.KindOf));
        Assert.Equal(0, endedWhileHeld);
        Assert.Equal([DataBroadcastFrames.CatalogKind, DataBroadcastFrames.ModuleKind], standing.Select(SideChannelReading.KindOf));
        Assert.Equal(1, rig.Logger.Ended);
        Assert.Single(supply.Opened);
    }

    [Fact]
    public async Task ASupplyThatRefusesForWantOfATunerLeavesOneLineOfTheReceptionAtInformation()
    {
        supply.Refusing = LiveRefusal.NoTunerFree;

        await manager.JoinAsync(EveryFrame, CancellationToken.None);

        WrittenLine told = Assert.Single(warnings.Saying("was refused as"));

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.StartsWith("Live reception of 32736:1024 was refused as NoTunerFree", told.Text, StringComparison.Ordinal);
        Assert.Equal(LiveRefusal.NoTunerFree, told.Value("Refusal"));
        Assert.Equal("held back for the test.", told.Value("Note"));
        Assert.Null(told.Thrown);
    }

    [Fact]
    public async Task ASupplyThatWillNotTuneLeavesItsRefusalAtWarning()
    {
        supply.Refusing = LiveRefusal.WouldNotTune;

        await manager.JoinAsync(EveryFrame, CancellationToken.None);

        WrittenLine told = Assert.Single(warnings.Saying("was refused as"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(LiveRefusal.WouldNotTune, told.Value("Refusal"));
    }

    [Fact]
    public async Task ASupplyThatFailsWhileOpeningRefusesTheViewerAndLeavesOneErrorCarryingWhatWasThrown()
    {
        InvalidOperationException failure = new("the supply failed in a way nobody named.");

        supply.FailingToOpen = failure;

        LiveJoin refused = await manager.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.Equal(LiveRefusal.DriverUnavailable, refused.Refusal);

        WrittenLine told = Assert.Single(warnings.At(LogLevel.Error));

        Assert.Equal("Live reception of 32736:1024 failed while it was being opened", told.Text);
        Assert.Same(failure, told.Thrown);
        Assert.Empty(warnings.Saying("was refused as"));
    }

    [Fact]
    public async Task AReceptionThatOpensSaysWhichDriverSessionItIs()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        WrittenLine told = Assert.Single(warnings.Saying("opened as driver session"));

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Equal("Live reception of 32736:1024 opened as driver session live-32736-1024", told.Text);
    }

    [Fact]
    public async Task ATranscoderThatWillNotStartLeavesOneWarningOfTheSessionSayingWhy()
    {
        transcoders.Failing = TranscoderFault.ProgrammeMissing;

        await manager.JoinAsync(EveryFrame, CancellationToken.None);

        WrittenLine told = Assert.Single(warnings.Saying("was refused as"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.StartsWith("A live session on", told.Text, StringComparison.Ordinal);
        Assert.Equal(EveryFrame.ToString(), told.Value("Key"));
        Assert.Equal(LiveRefusal.TranscoderWouldNotStart, told.Value("Refusal"));
        Assert.Equal("held back for the test.", told.Value("Note"));
    }

    [Fact]
    public async Task ASessionRefusedBecauseEveryPlaceIsTakenLeavesItsRefusalAtInformation()
    {
        TranscodeBudget one = new(new TranscodeBudgetSettings { AtOnce = 1 });
        LiveSessionManager crowded = Managing(one, new HeldTranscoders(one));

        await using ILiveViewing first = Seated(await crowded.JoinAsync(EveryFrame, CancellationToken.None));

        await crowded.JoinAsync(EveryField, CancellationToken.None);

        WrittenLine told = Assert.Single(warnings.Saying("was refused as"));

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Equal(EveryField.ToString(), told.Value("Key"));
        Assert.Equal(LiveRefusal.TooManyAlready, told.Value("Refusal"));
    }

    [Fact]
    public async Task ASessionThatFailsWhileItIsRaisedRefusesWhoeverWaitsAndLeavesOneErrorCarryingWhatWasThrown()
    {
        InvalidOperationException failure = new("the transcoder could not be started in a way nobody named.");

        transcoders.FailingToStart = failure;

        LiveJoin refused = await manager.JoinAsync(EveryFrame, CancellationToken.None);

        Assert.Equal(LiveRefusal.TranscoderWouldNotStart, refused.Refusal);

        WrittenLine told = Assert.Single(warnings.At(LogLevel.Error));

        Assert.Equal($"A live session on {EveryFrame} failed while it was being raised", told.Text);
        Assert.Same(failure, told.Thrown);
        await Eventually.Happens(() => supply.Opened[0].Disposed, "the stream is let go when the session failed");
        Assert.Empty(manager.Keys);
    }

    [Fact]
    public async Task AViewerWhoWaitedLongerThanTheLongestRaiseLeavesOneWarningOfTheSessionSayingSo()
    {
        transcoders.HeldUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<LiveJoin> first = manager.JoinAsync(EveryFrame, CancellationToken.None);
        Task<LiveJoin> second = manager.JoinAsync(EveryFrame, CancellationToken.None);

        await Eventually.Happens(() => supply.Opened.Count is 1, "the viewers secure the tuner");

        clock.Turn(LongestRaise);

        await first;
        await second;

        WrittenLine told = Assert.Single(warnings.Saying("was refused as"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(EveryFrame.ToString(), told.Value("Key"));
        Assert.Equal(LiveRefusal.TranscoderWouldNotStart, told.Value("Refusal"));
        Assert.Contains("the tuner was secured", told.Only("Note"), StringComparison.Ordinal);

        transcoders.HeldUntil.SetResult();
    }

    [Fact]
    public async Task ASessionClosedBeforeItEverShowedAPictureSaysHowFarItGotAndWhatTheTranscoderKept()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(
            () => warnings.Saying("without ever showing a picture").Count > 0,
            "the session says it closed without a picture");

        WrittenLine told = Assert.Single(warnings.Saying("without ever showing a picture"));

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Equal(EveryFrame.ToString(), told.Value("Key"));
        Assert.Equal(LiveStartupSegment.TranscoderStarted, told.Value("Segment"));
        Assert.Equal("live-32736-1024", told.Only("SessionId"));
        Assert.Null(told.Thrown);
        Assert.Empty(warnings.Endings);
    }

    [Fact]
    public async Task ASessionClosedAfterItsViewersLeftSaysHowLongItRanAndWhichDriverSessionItHeld()
    {
        ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));
        while ((await Next(viewing)).Channel is not LiveChannel.Picture)
        {
        }

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(
            () => warnings.Saying("A live session on").Any(line => line.Text.Contains(" closed after ", StringComparison.Ordinal)),
            "the session says it closed");

        WrittenLine told = Assert.Single(
            warnings.Saying("A live session on"),
            line => line.Text.Contains(" closed after ", StringComparison.Ordinal));

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.StartsWith($"A live session on {EveryFrame} closed after ", told.Text, StringComparison.Ordinal);
        Assert.EndsWith(" second(s), driver session live-32736-1024", told.Text, StringComparison.Ordinal);
        Assert.IsType<double>(told.Value("Seconds"));

        await Eventually.Happens(
            () => warnings.Saying("Live reception of").Any(line => line.Text.Contains(" closed after ", StringComparison.Ordinal)),
            "the reception says it closed");

        WrittenLine received = Assert.Single(
            warnings.Saying("Live reception of"),
            line => line.Text.Contains(" closed after ", StringComparison.Ordinal));

        Assert.Equal(LogLevel.Information, received.Level);
        Assert.Equal("live-32736-1024", received.Only("SessionId"));
        Assert.Empty(warnings.At(LogLevel.Warning, LogLevel.Error, LogLevel.Critical));
    }

    [Fact]
    public async Task TheFirstPictureIsToldWithTheDriverSessionAndTheEncoderThatMadeIt()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await transcoders.Raised[0].WriteAsync(Fmp4.Fragment(1_000));
        await Eventually.Happens(() => warnings.Startups.Count > 0, "the first picture is followed by the startup being told");

        IReadOnlyDictionary<string, object?> told = Assert.Single(warnings.Startups);

        Assert.Equal("live-32736-1024", told["SessionId"]?.ToString());
        Assert.Equal(LiveEncoder.Software, told["Encoder"]);
    }

    [Theory]
    [InlineData(LiveSupplyEnd.TakenForARecording, LogLevel.Information)]
    [InlineData(LiveSupplyEnd.DriverDraining, LogLevel.Information)]
    [InlineData(LiveSupplyEnd.StoppedByAnother, LogLevel.Information)]
    [InlineData(LiveSupplyEnd.WindowClosed, LogLevel.Warning)]
    [InlineData(LiveSupplyEnd.TunerFailed, LogLevel.Error)]
    [InlineData(LiveSupplyEnd.DriverLost, LogLevel.Error)]
    public async Task HowASupplyEndedOnItsOwnDecidesTheLevelOfTheLineTheReceptionLeaves(LiveSupplyEnd why, LogLevel level)
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);

        supply.Opened[0].Ending = LiveSupplyEnding.Of(why, "said by the supply of the test.");
        supply.Opened[0].NoMore();

        await Eventually.Happens(() => warnings.Saying($"ended as {why}").Count > 0, "the reception says how it ended");

        WrittenLine told = Assert.Single(warnings.Saying($"ended as {why}"));

        Assert.Equal(level, told.Level);
        Assert.Equal(why, told.Value("SupplyEnding"));
        Assert.Equal("said by the supply of the test.", told.Value("SupplyNote"));

        transcoders.Raised[0].NoMore();
        await Told();

        Assert.Equal(LogLevel.Information, Assert.Single(warnings.Saying("ended without being stopped")).Level);
    }

    [Fact]
    public async Task ASupplyThatStopsBeingReadWithoutSayingWhyLeavesOneErrorCarryingWhatBrokeTheReading()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        IOException broke = new("the socket to the driver was reset.");

        supply.Opened[0].Break(broke);

        await Eventually.Happens(() => warnings.Saying("stopped being read").Count > 0, "the reception says it stopped being read");

        WrittenLine told = Assert.Single(warnings.Saying("stopped being read"));

        Assert.Equal(LogLevel.Error, told.Level);
        Assert.Same(broke, told.Thrown);
        Assert.Equal("live-32736-1024", told.Only("SessionId"));
    }

    [Fact]
    public async Task AFeedThatFailsInAWayNobodyNamedLeavesTheSessionsEndingAtErrorCarryingWhatWasThrown()
    {
        await using ILiveViewing viewing = await Joined(EveryFrame);
        InvalidOperationException failure = new("the fragments could not be told apart in a way nobody named.");

        await transcoders.Raised[0].WriteAsync(Fmp4.Header);
        await Next(viewing);
        await Next(viewing);
        transcoders.Raised[0].Break(failure);

        await Told();

        WrittenLine told = Assert.Single(warnings.Saying("ended without being stopped"));

        Assert.Equal(LogLevel.Error, told.Level);
        Assert.Same(failure, told.Thrown);
    }

    [Fact]
    public async Task ATranscoderThatWillNotStopCleanlyLeavesOneErrorOfTheSessionCarryingWhatWasThrown()
    {
        ILiveViewing viewing = await Joined(EveryFrame);
        InvalidOperationException failure = new("the transcoder would not stop.");

        transcoders.Raised[0].FailingToStop = failure;

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => warnings.At(LogLevel.Error).Count > 0, "the failed teardown is told");

        WrittenLine told = Assert.Single(warnings.At(LogLevel.Error));

        Assert.Equal($"A live session on {EveryFrame} failed while it was being taken down", told.Text);
        Assert.Same(failure, told.Thrown);
    }

    [Fact]
    public async Task CaptionsThatStoppedBeingDrawnLeaveOneWarningWhenTheSessionIsTakenDown()
    {
        await using LiveSessionManager drawing = new(
            new LiveSessionSettings(linger: Linger),
            new LiveFanoutSettings(),
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            new DrawingTranscoders(transcoders, CaptionFlowFault.AFrameTooBigToHold),
            clock,
            events,
            warnings);

        ILiveViewing viewing = Seated(await drawing.JoinAsync(EveryFrame, CancellationToken.None));

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => warnings.Saying("stopped being drawn").Count > 0, "the caption fault is told");

        WrittenLine told = Assert.Single(warnings.Saying("stopped being drawn"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(EveryFrame.ToString(), told.Value("Key"));
        Assert.Equal(CaptionFlowFault.AFrameTooBigToHold, told.Value("CaptionFault"));
    }

    [Fact]
    public async Task CaptionsThatWereDrawnToTheEndLeaveNoLineAboutThem()
    {
        await using LiveSessionManager drawing = new(
            new LiveSessionSettings(linger: Linger),
            new LiveFanoutSettings(),
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            new DrawingTranscoders(transcoders, null),
            clock,
            events,
            warnings);

        ILiveViewing viewing = Seated(await drawing.JoinAsync(EveryFrame, CancellationToken.None));

        await viewing.DisposeAsync();
        clock.Turn(Linger);

        await Eventually.Happens(() => warnings.Saying("without ever showing a picture").Count > 0, "the session is taken down");

        Assert.Empty(warnings.Saying("stopped being drawn"));
    }

    [Fact]
    public async Task AReaderHandedAChannelThatSaysNothingInTimeLeavesOneWarningAndOneLineWhenItLeaves()
    {
        LiveHandover handed = await manager.HandOverAsync(Watched, CancellationToken.None);
        ILiveHandedOver carrying = handed.Handed!;

        Task<bool> reaching = carrying.ReachedAsync(CancellationToken.None).AsTask();

        clock.Turn(LongestRaise);

        Assert.False(await reaching.WaitAsync(Eventually.Patience));

        WrittenLine late = Assert.Single(warnings.Saying("reached the reader it was handed to"));

        Assert.Equal(LogLevel.Warning, late.Level);
        Assert.Equal(LongestRaise.TotalSeconds, late.Value("Seconds"));

        await carrying.DisposeAsync();

        WrittenLine left = Assert.Single(warnings.Saying("The reader handed the live reception of"));

        Assert.Equal(LogLevel.Information, left.Level);
        Assert.Equal(0L, left.Value("Dropped"));
    }

    [Fact]
    public async Task AReaderWhoGoesAwayBeforeAnythingReachesItLeavesNoWarning()
    {
        LiveHandover handed = await manager.HandOverAsync(Watched, CancellationToken.None);

        await using ILiveHandedOver carrying = handed.Handed!;
        using CancellationTokenSource gone = new();

        Task<bool> reaching = carrying.ReachedAsync(gone.Token).AsTask();

        await gone.CancelAsync();

        Assert.False(await reaching.WaitAsync(Eventually.Patience));
        Assert.Empty(warnings.At(LogLevel.Warning, LogLevel.Error, LogLevel.Critical));
    }

    private async Task<TaskCompletionSource> GivenUpOnWhileStillOpeningAsync()
    {
        TaskCompletionSource lettingGo = new(TaskCreationOptions.RunContinuationsAsynchronously);

        supply.AsIfThereWereOneTuner = true;
        supply.HeldUntil = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        supply.LettingGoOfAGivenUpOpening = lettingGo;

        using CancellationTokenSource givingUp = new();

        Task<LiveJoin> abandoned = manager.JoinAsync(EveryFrame, givingUp.Token);

        await Eventually.Happens(() => supply.Asked is 1, "the first viewer reaches the supply");
        await givingUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);

        supply.HeldUntil = null;

        return lettingGo;
    }

    private static ILiveViewing Seated(LiveJoin join)
    {
        Assert.True(join.Seated, join.Note);

        return join.Viewing!;
    }

    private static async Task Drained(ILiveViewing viewing)
    {
        while (await viewing.Frames.WaitToReadAsync().AsTask().WaitAsync(Eventually.Patience))
        {
            while (viewing.Frames.TryRead(out _))
            {
            }
        }
    }

    private async Task Told()
    {
        await Eventually.Happens(() => warnings.Endings.Count > 0, "how the session ended is told");
        await Eventually.Happens(
            () => budget.Running is 0 && supply.Opened.All(opened => opened.Disposed) && manager.Keys.Count is 0,
            "the session is torn down, its transcoder gone and its stream let go");
    }

    private static async Task<LiveFrame> Next(ILiveViewing viewing)
    {
        using CancellationTokenSource patience = new(Eventually.Patience);

        return await viewing.Frames.ReadAsync(patience.Token);
    }

    private static async Task Reached(ILiveViewing viewing, byte kind)
    {
        while (SideChannelReading.KindOf(await Next(viewing)) != kind)
        {
        }
    }

    private LiveSessionManager Managing(TranscodeBudget counting, HeldTranscoders? raising = null)
        => new(
            new LiveSessionSettings(
                linger: Linger,
                longestRaise: LongestRaise,
                heldAhead: HeldAhead,
                betweenHolds: BetweenHolds,
                longestWaitForATunerToComeFree: WaitForATunerToComeFree),
            new LiveFanoutSettings(),
            new LiveTranscodeSettings { StopGrace = StopGrace },
            supply,
            raising ?? new HeldTranscoders(counting),
            clock,
            events,
            warnings);

    private async Task<ILiveViewing> Joined(LiveSessionKey key)
        => Seated(await manager.JoinAsync(key, CancellationToken.None));

    private static Task Pour(PipedTransportStream into, int mouthfuls)
        => Task.Run(async () =>
        {
            for (int at = 0; at < mouthfuls; at++)
            {
                await into.WriteAsync(Mouthful);
            }
        });

    private static async Task Sooner(Func<bool> condition, string what)
    {
        long start = Environment.TickCount64;

        while (Environment.TickCount64 - start < SoonerThanATranscoderIsCutLooseFor.TotalMilliseconds)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }

        throw new TimeoutException($"Did not happen within {SoonerThanATranscoderIsCutLooseFor.TotalSeconds}s: {what}.");
    }

    private static long? Milliseconds(TimeSpan? elapsed)
        => elapsed is { } reached ? (long)Math.Round(reached.TotalMilliseconds) : null;

    private sealed class RecordedWarnings : ILogger<LiveSessionManager>
    {
        private readonly Lock gate = new();

        private readonly List<Exception> failures = [];

        private readonly List<IReadOnlyDictionary<string, object?>> startups = [];

        private readonly List<IReadOnlyDictionary<string, object?>> endings = [];

        private readonly List<string> stillsMissing = [];

        private readonly List<IReadOnlyDictionary<string, object?>> probedAgain = [];

        private readonly List<WrittenLine> lines = [];

        public IReadOnlyList<WrittenLine> Lines
        {
            get
            {
                lock (gate)
                {
                    return [.. lines];
                }
            }
        }

        public IReadOnlyList<WrittenLine> Saying(string text)
            => [.. Lines.Where(line => line.Text.Contains(text, StringComparison.Ordinal))];

        public IReadOnlyList<WrittenLine> At(params LogLevel[] levels)
            => [.. Lines.Where(line => levels.Contains(line.Level))];

        public IReadOnlyList<IReadOnlyDictionary<string, object?>> ProbedAgain
        {
            get
            {
                lock (gate)
                {
                    return [.. probedAgain];
                }
            }
        }

        public IReadOnlyList<string> StillsMissing
        {
            get
            {
                lock (gate)
                {
                    return [.. stillsMissing];
                }
            }
        }

        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Endings
        {
            get
            {
                lock (gate)
                {
                    return [.. endings];
                }
            }
        }

        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Startups
        {
            get
            {
                lock (gate)
                {
                    return [.. startups];
                }
            }
        }

        public IReadOnlyList<Exception> Failures
        {
            get
            {
                lock (gate)
                {
                    return [.. failures];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            lock (gate)
            {
                lines.Add(new WrittenLine(
                    nameof(LiveSessionManager),
                    logLevel,
                    formatter(state, exception),
                    state as IReadOnlyList<KeyValuePair<string, object?>> ?? [],
                    exception));
            }

            if (logLevel is LogLevel.Information
                && state is IReadOnlyList<KeyValuePair<string, object?>> said
                && said.Any(pair => string.Equals(pair.Key, "FirstFragmentMs", StringComparison.Ordinal)))
            {
                lock (gate)
                {
                    startups.Add(said.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
                }

                return;
            }

            if (logLevel is LogLevel.Information
                && state is IReadOnlyList<KeyValuePair<string, object?>> again
                && again.Any(pair => string.Equals(pair.Key, "ProbedAgainBytes", StringComparison.Ordinal)))
            {
                lock (gate)
                {
                    probedAgain.Add(again.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
                }

                return;
            }

            if (logLevel is LogLevel.Information
                && state is IReadOnlyList<KeyValuePair<string, object?>> missing
                && missing.FirstOrDefault(pair => string.Equals(pair.Key, "StillMissing", StringComparison.Ordinal)) is { Value: string why })
            {
                lock (gate)
                {
                    stillsMissing.Add(why);
                }

                return;
            }

            if (state is IReadOnlyList<KeyValuePair<string, object?>> ended
                && ended.Any(pair => string.Equals(pair.Key, "FirstPictureShown", StringComparison.Ordinal)))
            {
                lock (gate)
                {
                    endings.Add(ended.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
                }

                return;
            }

            if (logLevel < LogLevel.Warning || exception is null)
            {
                return;
            }

            lock (gate)
            {
                failures.Add(exception);
            }
        }
    }

    private sealed class DrawingTranscoders(ILiveTranscoderFactory inner, CaptionFlowFault? fault) : ILiveTranscoderFactory
    {
        public async Task<LiveTranscoderStart> StartAsync(
            ServiceId service,
            LiveProfile profile,
            VideoCodec format,
            SoundPlacement sound,
            StreamAttributes attributes,
            CaptionOutlet captions,
            LiveProbe probe,
            CancellationToken cancellationToken)
        {
            LiveTranscoderStart started = await inner.StartAsync(
                service,
                profile,
                format,
                sound,
                attributes,
                captions,
                probe,
                cancellationToken);

            return started.Transcoder is { } running
                ? LiveTranscoderStart.Started(new DrawnTranscoder(running, fault))
                : started;
        }
    }

    private sealed class DrawnTranscoder(ILiveTranscoder inner, CaptionFlowFault? fault) : ILiveTranscoder, ILiveCaptionDrawing
    {
        public LiveEncoderChoice Encoder => inner.Encoder;

        public Stream Input => inner.Input;

        public Stream Output => inner.Output;

        public ChannelReader<LiveFrame> Captions => inner.Captions;

        public Task<LiveStill> Still => inner.Still;

        public Task<TranscoderExit> Completion => inner.Completion;

        public Task Probed => inner.Probed;

        public Task<CaptionFlowFault?> Drawing { get; } = Task.FromResult(fault);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class HookedEvents : IAppEventPublisher
    {
        public Action Signalled { get; set; } = static () => { };

        public void Signal(AppEventName name) => Signalled();
    }

    private sealed class WatchingWhatTheDataBroadcastSays : ILogger<LiveSessionManager>, IDisposable
    {
        private readonly ManualResetEventSlim released = new(initialState: true);

        private readonly TaskCompletionSource holding = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource firstEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int refused;

        private int ended;

        public int Refused => Volatile.Read(ref refused);

        public int Ended => Volatile.Read(ref ended);

        public Task Holding => holding.Task;

        public Task FirstEnded => firstEnded.Task;

        public void HoldTheWordThatReadingStopped() => released.Reset();

        public void Release() => released.Set();

        public void Dispose() => released.Dispose();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string said = formatter(state, exception);

            if (said.Contains("was read to its end", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref ended);
                firstEnded.TrySetResult();
            }

            if (said.Contains("stopped being read: reading it failed", StringComparison.Ordinal) && !released.IsSet)
            {
                holding.TrySetResult();
                released.Wait(Eventually.Patience);
            }

            if (said.Contains("was left out", StringComparison.Ordinal) && Interlocked.Exchange(ref refused, 1) is 0)
            {
                throw new InvalidOperationException("the first carousel left out is refused for the test.");
            }
        }
    }

    private sealed class DataBroadcastRig : IAsyncDisposable
    {
        public WatchingWhatTheDataBroadcastSays Logger { get; } = new();

        public LiveSessionManager Manager { get; }

        public DataBroadcastRig(PipedSupply supply, TranscodeBudget budget, SilentEvents events)
        {
            Manager = new LiveSessionManager(
                new LiveSessionSettings(linger: TimeSpan.FromMinutes(5)),
                new LiveFanoutSettings(),
                new LiveTranscodeSettings(),
                supply,
                new HeldTranscoders(budget),
                new HandTurnedClock(new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero)),
                events,
                Logger);
        }

        public async Task<ILiveViewing> Joined(LiveSessionKey key)
            => Seated(await Manager.JoinAsync(key, CancellationToken.None));

        public async ValueTask DisposeAsync()
        {
            Logger.Release();
            await Manager.DisposeAsync();
            Logger.Dispose();
        }
    }

    private static byte[] AMouthful() => [.. Enumerable.Range(0, 4_000).Select(at => (byte)(at % 251))];

    private static async Task<byte[]> ReadAsync(Stream reading, int many)
    {
        byte[] heard = new byte[many];
        int filled = 0;

        while (filled < many)
        {
            int read = await reading
                .ReadAsync(heard.AsMemory(filled), CancellationToken.None)
                .AsTask()
                .WaitAsync(Eventually.Patience);

            if (read is 0)
            {
                break;
            }

            filled += read;
        }

        return [.. heard.Take(filled)];
    }
}

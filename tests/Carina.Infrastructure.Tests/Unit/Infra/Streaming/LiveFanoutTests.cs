using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[Trait("Category", "Unit")]
public sealed class LiveFanoutTests
{
    private const int Published = 40;

    private static readonly byte[] Payload = [0x0a, 0x0b, 0x0c];

    private static readonly LiveFrame PictureHeader = new(LiveChannel.PictureHeader, LivePts.Start, new byte[] { 0x00, 0x01 });

    private static readonly LiveFrame SoundHeader = new(LiveChannel.SoundHeader, LivePts.Start, new byte[] { 0x10, 0x01 });

    private static readonly LiveFrame CaptionHeader = LiveCaptions.Canvas(new VideoSize(1440, 1080));

    private static readonly byte[] Png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00];

    [Fact]
    public async Task AViewerThatJoinsIsHandedTheCaptionThatIsShowingRightAfterTheCaptionHeader()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(PictureHeader);
        fanout.Publish(CaptionHeader);
        fanout.Publish(Caption(1));
        fanout.Publish(Caption(2));
        fanout.Publish(Picture(3));

        await using ILiveViewing viewing = await Joined(fanout);

        List<LiveFrame> handed = Taken(viewing);

        Assert.Equal(
            [LiveChannel.PictureHeader, LiveChannel.CaptionHeader, LiveChannel.Caption],
            handed.Select(frame => frame.Channel).ToArray());
        Assert.Equal(2UL, handed[2].Pts.Value);
    }

    [Fact]
    public async Task ACaptionThatWasClearedIsNotHandedToAViewerThatJoinsAfterwards()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(CaptionHeader);
        fanout.Publish(Caption(1));
        fanout.Publish(LiveCaptions.Cleared(LivePts.Of(2UL)));

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal([LiveChannel.CaptionHeader], Taken(viewing).Select(frame => frame.Channel).ToArray());
        Assert.Equal([CaptionHeader], fanout.Kept);
    }

    [Fact]
    public async Task AClearReachesAViewerThatIsAlreadyWatching()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Caption(1));
        fanout.Publish(LiveCaptions.Cleared(LivePts.Of(2UL)));

        List<LiveFrame> handed = Taken(viewing);

        Assert.Equal(2, handed.Count);
        Assert.True(LiveCaptions.Clears(handed[1]));
    }

    [Fact]
    public async Task CaptionsAreNeverThrownAwayWhenTheBacklogIsFull()
    {
        LiveFanout fanout = new(Room(2));
        await using ILiveViewing viewing = await Joined(fanout);

        for (ulong pts = 0; pts < 5; pts++)
        {
            fanout.Publish(Picture(pts));
        }

        fanout.Publish(Caption(6));
        fanout.Publish(LiveCaptions.Cleared(LivePts.Of(7UL)));

        Assert.Equal(
            [LiveChannel.Picture, LiveChannel.Picture, LiveChannel.Caption, LiveChannel.Caption],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
        Assert.Equal(3L, viewing.Backlog.Dropped);
    }

    [Fact]
    public async Task AViewerThatJoinsIsHandedTheHeldHeaderAndThenTheNextPictureRatherThanAnyEarlierOne()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(1));
        fanout.Publish(Picture(2));
        fanout.Publish(Picture(3));

        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(4));

        Assert.Equal(
            [(LiveChannel.PictureHeader, 0UL), (LiveChannel.Picture, 4UL)],
            Taken(viewing).Select(frame => (frame.Channel, frame.Pts.Value)).ToArray());
    }

    [Fact]
    public async Task AViewerThatJoinsBeforeAnyHeaderIsHandedItTheMomentItArrives()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(PictureHeader);

        Assert.Equal([LiveChannel.PictureHeader], Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task TheLatestHeaderIsTheOneAViewerIsHanded()
    {
        LiveFanout fanout = new(Room(10));
        LiveFrame later = new(LiveChannel.PictureHeader, LivePts.Start, new byte[] { 0x00, 0x02 });

        fanout.Publish(PictureHeader);
        fanout.Publish(later);

        await using ILiveViewing viewing = await Joined(fanout);

        LiveFrame handed = Assert.Single(Taken(viewing));

        Assert.Equal(later.Payload.ToArray(), handed.Payload.ToArray());
        Assert.Equal([later], fanout.Kept);
    }

    [Fact]
    public async Task BothHeadersAreHandedInChannelOrderWhicheverArrivedFirst()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(SoundHeader);
        fanout.Publish(PictureHeader);

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal(
            [LiveChannel.PictureHeader, LiveChannel.SoundHeader],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task AHeaderThatArrivesAgainReachesAViewerThatIsAlreadyWatching()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(1));
        fanout.Publish(PictureHeader);

        Assert.Equal(
            [LiveChannel.PictureHeader, LiveChannel.Picture, LiveChannel.PictureHeader],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task PicturesBeyondTheBacklogAreThrownAwayAndCountedAndTheOldestAreTheOnesKept()
    {
        LiveFanout fanout = new(Room(3));
        await using ILiveViewing viewing = await Joined(fanout);

        for (ulong pts = 0; pts < 20; pts++)
        {
            fanout.Publish(Picture(pts));
        }

        Assert.Equal(new LiveBacklog(3, 17L), viewing.Backlog);
        Assert.Equal([0UL, 1UL, 2UL], Taken(viewing).Select(frame => frame.Pts.Value).ToArray());
        Assert.Equal(new LiveBacklog(0, 17L), viewing.Backlog);
    }

    [Fact]
    public async Task TheHeaderAndControlAreNotThrownAwayWhenTheBacklogIsFull()
    {
        LiveFanout fanout = new(Room(3));
        await using ILiveViewing viewing = await Joined(fanout);

        for (ulong pts = 0; pts < 5; pts++)
        {
            fanout.Publish(Picture(pts));
        }

        fanout.Publish(PictureHeader);
        fanout.Publish(LiveControls.Frame(LiveControl.Ping));

        Assert.Equal(
            [LiveChannel.Picture, LiveChannel.Picture, LiveChannel.Picture, LiveChannel.PictureHeader, LiveChannel.Control],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
        Assert.Equal(2L, viewing.Backlog.Dropped);
    }

    [Fact]
    public async Task SoundIsThrownAwayOnTheSameTermsAsPicture()
    {
        LiveFanout fanout = new(Room(2));
        await using ILiveViewing viewing = await Joined(fanout);

        for (ulong pts = 0; pts < 5; pts++)
        {
            fanout.Publish(Sound(pts));
        }

        Assert.Equal(new LiveBacklog(2, 3L), viewing.Backlog);
    }

    [Fact]
    public async Task PictureAndSoundShareOneBacklog()
    {
        LiveFanout fanout = new(Room(2));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(1));
        fanout.Publish(Sound(1));
        fanout.Publish(Picture(2));

        Assert.Equal(new LiveBacklog(2, 1L), viewing.Backlog);
    }

    [Fact]
    public async Task AViewerThatReadsMakesRoomAndStopsLosingPictures()
    {
        LiveFanout fanout = new(Room(3));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));
        fanout.Publish(Picture(2));

        Assert.True(viewing.Frames.TryRead(out _));
        Assert.True(viewing.Frames.TryRead(out _));
        Assert.Equal(new LiveBacklog(1, 0L), viewing.Backlog);

        fanout.Publish(Picture(3));
        fanout.Publish(Picture(4));

        Assert.Equal(new LiveBacklog(3, 0L), viewing.Backlog);

        fanout.Publish(Picture(5));

        Assert.Equal(new LiveBacklog(3, 1L), viewing.Backlog);
    }

    [Fact]
    public async Task ReadingAHeaderOrControlDoesNotMakeRoomInTheBacklog()
    {
        LiveFanout fanout = new(Room(2));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));

        Assert.True(viewing.Frames.TryRead(out LiveFrame? first));
        Assert.Equal(LiveChannel.PictureHeader, first?.Channel);
        Assert.Equal(new LiveBacklog(2, 0L), viewing.Backlog);
    }

    [Fact]
    public async Task EachViewerHasABacklogOfItsOwn()
    {
        LiveFanout fanout = new(Room(3));
        await using ILiveViewing prompt = await Joined(fanout);
        await using ILiveViewing stalled = await Joined(fanout);
        List<LiveFrame> received = [];

        for (ulong pts = 0; pts < 100; pts++)
        {
            fanout.Publish(Picture(pts));
            received.AddRange(Taken(prompt));
        }

        Assert.Equal(100, received.Count);
        Assert.Equal(LiveBacklog.Empty, prompt.Backlog);
        Assert.Equal(new LiveBacklog(3, 97L), stalled.Backlog);
    }

    [Fact]
    public async Task AViewerThatNeverReadsDoesNotDelayTheOthers()
    {
        LiveFanout fanout = new(Room(3));
        await using ILiveViewing prompt = await Joined(fanout);
        await using ILiveViewing stalled = await Joined(fanout);
        const int Published = 300;
        using SemaphoreSlim taken = new(0);

        Task<int> reading = Task.Run(async () =>
        {
            int read = 0;

            await foreach (LiveFrame _ in prompt.Frames.ReadAllAsync())
            {
                read++;
                taken.Release();
            }

            return read;
        });

        for (ulong pts = 0; pts < Published; pts++)
        {
            fanout.Publish(Picture(pts));

            Assert.True(await taken.WaitAsync(Eventually.Patience), $"frame {pts} reached the viewer that reads");
        }

        fanout.End();

        Assert.Equal(Published, await reading);
        Assert.Equal(LiveBacklog.Empty, prompt.Backlog);
        Assert.Equal(new LiveBacklog(3, Published - 3), stalled.Backlog);
    }

    [Fact]
    public async Task FramesReachAViewerInTheOrderTheyWerePublished()
    {
        LiveFanout fanout = new(Room(100));
        await using ILiveViewing viewing = await Joined(fanout);

        for (ulong pts = 0; pts < 50; pts++)
        {
            fanout.Publish(pts % 2 is 0 ? Picture(pts) : Sound(pts));
        }

        Assert.Equal(Enumerable.Range(0, 50).Select(pts => (ulong)pts), Taken(viewing).Select(frame => frame.Pts.Value));
    }

    [Fact]
    public async Task AViewerThatLeavesIsForgottenAndItsQueueIsEmptied()
    {
        LiveFanout fanout = new(Room(10));
        ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));

        Assert.Equal(1, fanout.Viewers);

        await viewing.DisposeAsync();

        Assert.Equal(0, fanout.Viewers);
        Assert.Equal(LiveBacklog.Empty, viewing.Backlog);
        Assert.False(viewing.Frames.TryRead(out _));
        Assert.True(viewing.Frames.Completion.IsCompletedSuccessfully);

        fanout.Publish(Picture(2));
        fanout.Publish(PictureHeader);

        Assert.Equal(LiveBacklog.Empty, viewing.Backlog);
        Assert.False(viewing.Frames.TryRead(out _));
    }

    [Fact]
    public async Task WhatAViewerHadAlreadyLostIsStillOnRecordAfterItLeaves()
    {
        LiveFanout fanout = new(Room(1));
        ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));
        fanout.Publish(Picture(2));

        await viewing.DisposeAsync();

        Assert.Equal(new LiveBacklog(0, 2L), viewing.Backlog);
    }

    [Fact]
    public async Task WhatEveryViewerLostIsAddedUpForTheFanoutIncludingThoseWhoHaveLeft()
    {
        LiveFanout fanout = new(Room(1));
        ILiveViewing leaving = await Joined(fanout);
        await using ILiveViewing staying = await Joined(fanout);

        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));
        fanout.Publish(Picture(2));

        Assert.Equal(4L, fanout.Dropped);

        await leaving.DisposeAsync();

        Assert.Equal(4L, fanout.Dropped);

        fanout.Publish(Picture(3));

        Assert.Equal(5L, fanout.Dropped);
    }

    [Fact]
    public async Task TheFanoutReportsHowFarBehindTheFurthestBehindViewerIsRightNow()
    {
        LiveFanout fanout = new(Room(10));

        Assert.Equal(0, fanout.Queued);

        await using ILiveViewing nearby = await Joined(fanout);
        await using ILiveViewing behind = await Joined(fanout);

        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));
        fanout.Publish(Picture(2));

        Assert.Equal(3, fanout.Queued);

        await nearby.Frames.ReadAsync();
        await nearby.Frames.ReadAsync();
        await nearby.Frames.ReadAsync();

        Assert.Equal(3, fanout.Queued);
        Assert.Equal(0, nearby.Backlog.Queued);
        Assert.Equal(3, behind.Backlog.Queued);
    }

    [Fact]
    public async Task AFanoutNobodyIsWatchingIsBehindOnNothing()
    {
        LiveFanout fanout = new(Room(10));
        ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(0));

        Assert.Equal(1, fanout.Queued);

        await viewing.DisposeAsync();

        Assert.Equal(0, fanout.Queued);
    }

    [Fact]
    public async Task AFanoutNobodyHasLostAnythingOnHasThrownNothingAway()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(0));

        Assert.Equal(0L, fanout.Dropped);
    }

    [Fact]
    public async Task LeavingTwiceIsLeavingOnce()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing other = await Joined(fanout);
        ILiveViewing viewing = await Joined(fanout);

        await viewing.DisposeAsync();
        await viewing.DisposeAsync();

        Assert.Equal(1, fanout.Viewers);
    }

    [Fact]
    public async Task OneViewerLeavingTakesNothingFromAnother()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing staying = await Joined(fanout);
        ILiveViewing leaving = await Joined(fanout);

        fanout.Publish(Picture(0));

        await leaving.DisposeAsync();

        fanout.Publish(Picture(1));

        Assert.Equal([0UL, 1UL], Taken(staying).Select(frame => frame.Pts.Value).ToArray());
    }

    [Fact]
    public async Task WhenTheSourceEndsEveryViewerIsToldAndNobodyNewIsAdmitted()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing one = await Joined(fanout);
        await using ILiveViewing another = await Joined(fanout);

        fanout.End();

        await one.Frames.Completion;
        await another.Frames.Completion;

        Assert.True(fanout.Ended);
        Assert.Null(fanout.Fault);
        Assert.Null(await fanout.JoinAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WhatWasQueuedBeforeTheEndIsStillHandedOverAfterIt()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(Picture(0));
        fanout.Publish(Picture(1));
        fanout.End();

        Assert.Equal([0UL, 1UL], Taken(viewing).Select(frame => frame.Pts.Value).ToArray());
        Assert.True(viewing.Frames.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task WhenTheSourceBreaksEveryViewerIsToldItBrokeRatherThanEnded()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Break(LiveFragmentFault.StoppedPartWayThrough);

        LiveSourceBrokeException broke =
            await Assert.ThrowsAsync<LiveSourceBrokeException>(() => viewing.Frames.Completion);

        Assert.Equal(LiveFragmentFault.StoppedPartWayThrough, broke.Fault);
        Assert.True(fanout.Ended);
        Assert.Equal(LiveFragmentFault.StoppedPartWayThrough, fanout.Fault);
        Assert.Null(await fanout.JoinAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TheFirstEndingIsTheOneThatCounts()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.End();
        fanout.Break(LiveFragmentFault.ABoxWithoutAnEnd);

        Assert.Null(fanout.Fault);
        Assert.True(viewing.Frames.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public void PublishingAfterTheEndReachesNobodyAndBreaksNothing()
    {
        LiveFanout fanout = new(Room(10));

        fanout.End();
        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(0));

        Assert.Empty(fanout.Kept);
        Assert.Equal(0, fanout.Viewers);
    }

    [Fact]
    public void PublishingWithNobodyWatchingCostsNothingAndStillKeepsTheHeader()
    {
        LiveFanout fanout = new(Room(1));

        fanout.Publish(PictureHeader);

        for (ulong pts = 0; pts < 1_000; pts++)
        {
            fanout.Publish(Picture(pts));
        }

        Assert.Equal(0, fanout.Viewers);
        Assert.Equal([PictureHeader], fanout.Kept);
    }

    [Fact]
    public async Task AJoinAlreadyCalledOffIsNotAdmitted()
    {
        LiveFanout fanout = new(Room(10));
        using CancellationTokenSource calledOff = new();

        await calledOff.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await fanout.JoinAsync(calledOff.Token));
        Assert.Equal(0, fanout.Viewers);
    }

    [Fact]
    public async Task ANewViewerStartsWithAnEmptyBacklog()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(PictureHeader);
        fanout.Publish(SoundHeader);

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal(LiveBacklog.Empty, viewing.Backlog);
    }

    [Fact]
    public async Task WaitingToReadWakesWhenAFrameIsPublished()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        ValueTask<bool> waiting = viewing.Frames.WaitToReadAsync();

        Assert.False(waiting.IsCompleted);

        fanout.Publish(Picture(0));

        Assert.True(await waiting);
    }

    [Fact]
    public async Task TheReaderSaysHowManyFramesOfAnyKindAreWaiting()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(0));

        Assert.True(viewing.Frames.CanCount);
        Assert.Equal(2, viewing.Frames.Count);
        Assert.True(viewing.Frames.CanPeek);
        Assert.True(viewing.Frames.TryPeek(out LiveFrame? peeked));
        Assert.Equal(LiveChannel.PictureHeader, peeked?.Channel);
        Assert.Equal(1, viewing.Backlog.Queued);
    }

    [Fact(DisplayName = "BR-BD-004: what is kept of the data broadcast is the whole set it was last published with, in its order")]
    public async Task WhatIsKeptOfTheDataBroadcastIsTheWholeSetItWasLastPublishedWith()
    {
        LiveFanout fanout = new(Room(10));
        LiveFrame catalog = Data(1, 0x01);
        LiveFrame module = Data(2, 0x02);
        LiveFrame another = Data(3, 0x02);

        fanout.Publish(PictureHeader);
        fanout.Publish(catalog, [catalog]);
        fanout.Publish(module, [catalog, module]);
        fanout.Publish(another, [catalog, module, another]);
        fanout.Publish(Data(4, 0x03), [catalog, module, another]);

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal(
            [(LiveChannel.PictureHeader, 0UL), (LiveChannel.DataBroadcast, 1UL), (LiveChannel.DataBroadcast, 2UL), (LiveChannel.DataBroadcast, 3UL)],
            Taken(viewing).Select(frame => (frame.Channel, frame.Pts.Value)).ToArray());
    }

    [Fact(DisplayName = "BR-BS-002: a set published afterwards replaces what was kept of the data broadcast")]
    public async Task ASetPublishedAfterwardsReplacesWhatWasKept()
    {
        LiveFanout fanout = new(Room(10));
        LiveFrame catalog = Data(1, 0x01);
        LiveFrame module = Data(2, 0x02);
        LiveFrame absent = Data(3, 0x04);

        fanout.Publish(module, [catalog, module]);
        fanout.Publish(absent, [absent]);

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal([absent], Taken(viewing));
    }

    [Fact]
    public void ASetOfAnotherChannelOrOfAChannelThatIsNotKeptIsRefused()
    {
        LiveFanout fanout = new(Room(10));

        Assert.Throws<ArgumentException>(() => fanout.Publish(Data(1, 0x01), [Caption(1)]));
        Assert.Throws<ArgumentException>(() => fanout.Publish(Picture(1), [Picture(1)]));
    }

    [Fact(DisplayName = "BR-BD-004: the data broadcast is not counted in the backlog nor among the pictures dropped, but a viewer whose backlog is full goes without it")]
    public async Task TheDataBroadcastIsNotCountedButIsCutWhenTheBacklogIsFull()
    {
        LiveFanout fanout = new(Room(2));
        await using ILiveViewing viewing = await Joined(fanout);
        LiveFrame catalog = Data(1, 0x01);

        fanout.Publish(catalog, [catalog]);
        fanout.Publish(Picture(2));

        Assert.Equal(1, viewing.Backlog.Queued);

        fanout.Publish(Picture(3));
        fanout.Publish(Data(4, 0x02), [catalog]);
        fanout.Publish(Caption(5));

        Assert.Equal(0L, viewing.Backlog.Dropped);

        fanout.Publish(Picture(6));

        Assert.Equal(1L, viewing.Backlog.Dropped);
        Assert.Equal(
            [LiveChannel.DataBroadcast, LiveChannel.Picture, LiveChannel.Picture, LiveChannel.Caption],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact(DisplayName = "BR-BD-004: frames published at one go reach a viewer once each and leave the set kept once")]
    public async Task FramesPublishedAtOneGoReachAViewerOnceEachAndLeaveTheSetKeptOnce()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing watching = await Joined(fanout);
        LiveFrame catalog = Data(1, 0x01);
        LiveFrame module = Data(2, 0x02);

        fanout.Publish([catalog, module], [catalog, module]);

        await using ILiveViewing late = await Joined(fanout);

        Assert.Equal([catalog, module], Taken(watching));
        Assert.Equal([catalog, module], Taken(late));
        Assert.Equal([catalog, module], fanout.Kept);
        Assert.Throws<ArgumentException>(() => fanout.Publish([], [catalog]));
    }

    [Fact]
    public async Task AFanoutHandsWhoeverJoinsTheStartupItWasGivenAndNothingWhenItHadNone()
    {
        LiveFanout plain = new(Room(10));
        StartupHeld held = new();
        LiveFanout told = new(Room(10), held);

        await using ILiveViewing unaware = await Joined(plain);
        await using ILiveViewing aware = await Joined(told);

        Assert.Null(unaware.Startup);
        Assert.Same(held, aware.Startup);
    }

    [Fact]
    public async Task AViewerThatStopsReadingKeepsOnlyItsBacklogAndLosesTheRestUntilItIsCutOff()
    {
        LiveFanout fanout = new(new LiveFanoutSettings { LongestBacklog = 3 });
        await using ILiveViewing draining = await Joined(fanout);
        await using ILiveViewing stalled = await Joined(fanout);

        for (ulong pts = 0; pts < Published; pts++)
        {
            fanout.Publish(new LiveFrame(LiveChannel.Picture, LivePts.Of(pts), Payload));
        }

        fanout.End();

        using CancellationTokenSource cut = new();
        Task<SlowViewing> stalling = SlowViewer.StallingAfter(2).WatchAsync(stalled, cut.Token);
        SlowViewing read = await SlowViewer.ReadingOneEvery(TimeSpan.Zero).WatchAsync(draining, CancellationToken.None);

        Assert.False(stalling.IsCompleted);

        await cut.CancelAsync();

        SlowViewing stuck = await stalling;

        Assert.Equal(3, read.Received);
        Assert.Equal(new LiveBacklog(0, Published - 3), read.Backlog);
        Assert.Equal(2, stuck.Received);
        Assert.Equal(new LiveBacklog(1, Published - 3), stuck.Backlog);
    }

    [Fact]
    public async Task AViewerThatPausesBetweenFramesDropsSomeAndEverythingPublishedIsEitherReceivedOrDropped()
    {
        LiveFanout fanout = new(new LiveFanoutSettings { LongestBacklog = 3 });
        await using ILiveViewing slow = await Joined(fanout);

        Task<SlowViewing> watching = SlowViewer
            .ReadingOneEvery(TimeSpan.FromMilliseconds(20))
            .WatchAsync(slow, CancellationToken.None);

        for (ulong pts = 0; pts < Published; pts++)
        {
            fanout.Publish(new LiveFrame(LiveChannel.Picture, LivePts.Of(pts), Payload));
        }

        fanout.End();

        SlowViewing watched = await watching;

        Assert.InRange(watched.Backlog.Dropped, 1L, Published - 3);
        Assert.Equal(Published, watched.Received + watched.Backlog.Dropped);
        Assert.Equal(0, watched.Backlog.Queued);
    }

    [Fact]
    public async Task AViewerThatIsCutOffReportsWhatItReceivedUntilThen()
    {
        LiveFanout fanout = new(new LiveFanoutSettings { LongestBacklog = 3 });
        await using ILiveViewing viewing = await Joined(fanout);
        using CancellationTokenSource cut = new();

        fanout.Publish(new LiveFrame(LiveChannel.Picture, LivePts.Start, Payload));

        Task<SlowViewing> watching = SlowViewer.ReadingOneEvery(TimeSpan.Zero).WatchAsync(viewing, cut.Token);

        await Task.Delay(TimeSpan.FromMilliseconds(50));
        await cut.CancelAsync();

        Assert.Equal(1, (await watching).Received);
    }

    [Fact]
    public void TheMeasuredPaceIsTheOneTheFanoutWasProvedAgainst()
        => Assert.Equal(TimeSpan.FromMilliseconds(400), SlowViewer.MeasuredPace);

    [Fact]
    public async Task AStillMadeBeforeThePictureMovesReachesTheViewersAlreadyWatching()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        Assert.True(fanout.PublishStill(Still(3)));

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(3));

        Assert.Equal(
            [LiveChannel.Still, LiveChannel.PictureHeader, LiveChannel.Picture],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task AViewerThatJoinsBeforeThePictureMovesIsHandedTheStillAheadOfTheHeldHeaders()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(PictureHeader);
        fanout.PublishStill(Still(3));
        fanout.Publish(SoundHeader);

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal(
            [LiveChannel.Still, LiveChannel.PictureHeader, LiveChannel.SoundHeader],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task AStillMadeAfterThePictureMovedIsNotSent()
    {
        LiveFanout fanout = new(Room(10));
        await using ILiveViewing viewing = await Joined(fanout);

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(3));

        Assert.False(fanout.PublishStill(Still(3)));
        Assert.Equal(
            [LiveChannel.PictureHeader, LiveChannel.Picture],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task AViewerThatJoinsAfterThePictureMovedIsNeverHandedTheStill()
    {
        LiveFanout fanout = new(Room(10));

        fanout.PublishStill(Still(3));
        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(3));

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal([LiveChannel.PictureHeader], Taken(viewing).Select(frame => frame.Channel).ToArray());
        Assert.DoesNotContain(fanout.Kept, frame => frame.Channel is LiveChannel.Still);
    }

    [Fact]
    public async Task AStillIsNeverCutFromABacklogThatIsFull()
    {
        LiveFanout fanout = new(Room(2));
        await using ILiveViewing viewing = await Joined(fanout);

        for (ulong pts = 0; pts < 4; pts++)
        {
            fanout.Publish(Sound(pts));
        }

        Assert.True(fanout.PublishStill(Still(5)));
        Assert.Equal(
            [LiveChannel.Sound, LiveChannel.Sound, LiveChannel.Still],
            Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public async Task AStillPublishedLikeAnyOtherFrameIsTreatedAsAStill()
    {
        LiveFanout fanout = new(Room(10));

        fanout.Publish(PictureHeader);
        fanout.Publish(Picture(3));
        fanout.Publish(Still(3));

        await using ILiveViewing viewing = await Joined(fanout);

        Assert.Equal([LiveChannel.PictureHeader], Taken(viewing).Select(frame => frame.Channel).ToArray());
    }

    [Fact]
    public void NothingButAStillIsPublishedAsOneAndNoStillIsSentOnceTheFanoutHasEnded()
    {
        LiveFanout fanout = new(Room(10));

        Assert.Throws<ArgumentException>(() => fanout.PublishStill(PictureHeader));
        Assert.Throws<ArgumentNullException>(() => fanout.PublishStill(null!));

        fanout.End();

        Assert.False(fanout.PublishStill(Still(3)));
    }

    private static LiveFrame Still(ulong pts) => LiveStill.Of(LivePts.Of(pts), new byte[] { 0xff, 0xd8, 0xff, 0xd9 }).Frame!;

    private static LiveFrame Caption(ulong pts)
        => LiveCaptions.Shown(LivePts.Of(pts), new CaptionPicture(10, 20, 30, 40, Png));

    private static LiveFrame Data(ulong pts, byte kind) => new(LiveChannel.DataBroadcast, LivePts.Of(pts), new byte[] { kind });

    private static LiveFanoutSettings Room(int frames) => new() { LongestBacklog = frames };

    private static LiveFrame Picture(ulong pts) => new(LiveChannel.Picture, LivePts.Of(pts), Payload);

    private static LiveFrame Sound(ulong pts) => new(LiveChannel.Sound, LivePts.Of(pts), Payload);

    private static async Task<ILiveViewing> Joined(LiveFanout fanout)
    {
        ILiveViewing? viewing = await fanout.JoinAsync(CancellationToken.None);

        Assert.NotNull(viewing);

        return viewing;
    }

    private static List<LiveFrame> Taken(ILiveViewing viewing)
    {
        List<LiveFrame> taken = [];

        while (viewing.Frames.TryRead(out LiveFrame? frame))
        {
            taken.Add(frame);
        }

        return taken;
    }

    private sealed class StartupHeld : ILiveStartup
    {
        public LiveStartup? Current => LiveStartup.NotStarted;

        public Task Advanced { get; } = new TaskCompletionSource().Task;
    }
}

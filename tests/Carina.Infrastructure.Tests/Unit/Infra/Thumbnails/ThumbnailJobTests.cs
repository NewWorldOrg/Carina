using Carina.Domain.Channels;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Clocks;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.Infrastructure.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Thumbnails;

[Trait("Category", "Unit")]
public sealed class ThumbnailJobTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly OutputRoot Elsewhere = new("elsewhere");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    [Fact]
    public async Task ARecordingThatFailedIsSkippedAndNothingIsEverRun()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Failed));
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Empty(renderer.Asked);
        Assert.Equal(ThumbnailState.Skipped, Assert.Single(worklist.Written).State);
        Assert.Null(Assert.Single(worklist.Written).Fault);
        Assert.Equal((1, 0, 1, 0, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
    }

    [Fact]
    public async Task ARecordingThatWasCutShortIsIllustratedAllTheSame()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Truncated));
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Single(renderer.Asked);
        Assert.Equal(ThumbnailState.Ready, Assert.Single(worklist.Written).State);
        Assert.Equal((1, 1, 0, 0, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
    }

    [Fact]
    public async Task ARecordingThatFinishedIsIllustratedToo()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        await job.RunAsync(Cancel);

        Assert.Single(renderer.Asked);
        Assert.Equal(ThumbnailState.Ready, Assert.Single(worklist.Written).State);
    }

    [Fact]
    public async Task ThePictureIsTakenWhereTheRuleSaysAndReadOutOfTheRootTheLedgerNames()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Truncated, TimeSpan.FromSeconds(90));
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        await job.RunAsync(Cancel);

        Assert.True(renderer.Asked.TryDequeue(out ThumbnailRequest? asked));
        Assert.Equal(TimeSpan.FromSeconds(30), asked!.At);
        Assert.Equal($"/srv/bulk/{subject.FileName.Value}", asked.Source);
        Assert.Equal($"/srv/pictures/{subject.Id.Wire}.jpg", asked.Destination);
    }

    [Fact]
    public void ThePictureIsAJpeg() => Assert.Equal(".jpg", ThumbnailJob.Extension);

    [Fact]
    public async Task AFailureIsKeptOnTheRecordingWithTheClassItBelongsTo()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(_ => ThumbnailRender.Refused(234, "invalid data")));

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Illustrated written = Assert.Single(worklist.Written);
        Assert.Equal(ThumbnailState.Failed, written.State);
        Assert.Equal(ThumbnailFault.Refused, written.Fault);
        Assert.Equal((1, 0, 0, 1, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
    }

    [Fact]
    public async Task APassCountsEachOfTheThreeAnswersSeparately()
    {
        ThumbnailSubject unwanted = Subject(RecordingOutcome.Failed);
        ThumbnailSubject stubborn = Subject(RecordingOutcome.Complete);
        ThumbnailSubject willing = Subject(RecordingOutcome.Truncated);
        HeldWorklist worklist = new HeldWorklist().Holding(unwanted, stubborn, willing);
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(request =>
                request.Source.Contains(stubborn.Id.Wire, StringComparison.Ordinal)
                    ? ThumbnailRender.Failed(ThumbnailFault.TimedOut, "took too long")
                    : ThumbnailRender.Drawn()));

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal((3, 1, 1, 1, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
        Assert.Equal(0, pass.LeftForNextTime);
        Assert.Equal(
            [
                (unwanted.Id, ThumbnailState.Skipped),
                (stubborn.Id, ThumbnailState.Failed),
                (willing.Id, ThumbnailState.Ready),
            ],
            worklist.Written.Select(written => (written.Id, written.State)).ToArray());
    }

    [Fact]
    public async Task ARendererThatFallsOverLeavesTheRecordingWhereItWasAndDoesNotEscape()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new ThrowingRenderer());

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal((1, 0, 0, 0, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
        Assert.Equal(1, pass.LeftForNextTime);
    }

    [Fact]
    public async Task OneRecordingFallingOverDoesNotStopTheNextOne()
    {
        ThumbnailSubject first = Subject(RecordingOutcome.Complete);
        ThumbnailSubject second = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist().Holding(first, second);
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(request =>
                request.Source.Contains(first.Id.Wire, StringComparison.Ordinal)
                    ? throw new InvalidOperationException("the renderer fell over")
                    : ThumbnailRender.Drawn()));

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal(second.Id, Assert.Single(worklist.Written).Id);
        Assert.Equal((2, 1, 0, 0, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
    }

    [Fact]
    public async Task ARootNobodyToldThisProcessAboutIsNeverReadAndIsCountedWhereAPersonCanSeeIt()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(
            Subject(RecordingOutcome.Complete, root: Elsewhere),
            Subject(RecordingOutcome.Complete, root: Elsewhere),
            Subject(RecordingOutcome.Complete));
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer, Settings with { AtMostAPass = 2 });

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal(["bulk"], worklist.AskedWithin.Select(root => root.Value));
        Assert.Single(renderer.Asked);
        Assert.Equal((1, 1, 0, 0, 2), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
        Assert.Equal(0, pass.LeftForNextTime);
    }

    [Fact]
    public async Task RecordingsUnderARootOutOfReachDoNotHoldUpTheOnesUnderARootWithinIt()
    {
        ThumbnailSubject within = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist();
        worklist.Holding([.. Enumerable
            .Range(0, 8)
            .Select(_ => Subject(RecordingOutcome.Complete, root: Elsewhere))
            .Append(within)]);
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer, Settings with { AtMostAPass = 8 });

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal(within.Id, Assert.Single(worklist.Written).Id);
        Assert.Equal(ThumbnailState.Ready, worklist.Written[0].State);
        Assert.Equal((1, 1, 0, 0, 8), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
    }

    [Fact]
    public async Task APassAsksForNoMoreThanItWasToldTo()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(
            Subject(RecordingOutcome.Complete),
            Subject(RecordingOutcome.Complete),
            Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), Settings with { AtMostAPass = 2 });

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal(2, worklist.AskedFor);
        Assert.Equal((2, 2, 0, 0, 0), (pass.Read, pass.Drawn, pass.Skipped, pass.Failed, pass.OutOfReach));
    }

    [Fact]
    public async Task WithNowhereToPutThemNothingIsEvenRead()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), Settings with { WrittenTo = null });

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.True(pass.NowhereToPutThem);
        Assert.Equal(0, worklist.Reads);
    }

    [Fact]
    public async Task ASecondPassIsRefusedWhileTheFirstIsStillGoing()
    {
        var worklist = new HeldWorklist { Gate = new TaskCompletionSource() };
        worklist.Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new HeldRenderer());

        Task<ThumbnailPass> first = job.RunAsync(Cancel);
        await Eventually.Happens(() => worklist.Reads is 1, "the first pass never reached the worklist");

        ThumbnailPass second = await job.RunAsync(Cancel).WaitAsync(Eventually.Patience);

        Assert.True(second.AlreadyRunning);
        Assert.Equal(1, worklist.Reads);

        worklist.Gate!.SetResult();

        Assert.False((await first).AlreadyRunning);
    }

    [Fact]
    public async Task TheLoopSweepsOnceItsFirstWaitIsOverAndKeepsSweepingAfterThat()
    {
        HurriedClock clock = new();
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(),
            Settings with { BeforeFirstPass = TimeSpan.FromMinutes(3), BetweenPasses = TimeSpan.FromHours(2) },
            clock);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => worklist.Reads >= 2, "the loop never passed twice");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([TimeSpan.FromMinutes(3), TimeSpan.FromHours(2)], clock.Waits.Take(2).ToArray());
    }

    [Fact]
    public async Task ANudgeStartsAPassWithoutWaitingForTheTimerAndTheCadenceHoldsAfterIt()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), clock: new StillClock());
        using CancellationTokenSource stopping = new();

        await job.StartAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        int beforeTheNudge = worklist.Reads;
        job.Nudge();
        await Eventually.Happens(() => worklist.Reads >= 1, "the nudge never started a pass");
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal(0, beforeTheNudge);
        Assert.Equal(1, worklist.Reads);
    }

    [Fact]
    public async Task WithoutANudgeTheLoopWaitsForItsTimer()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), clock: new StillClock());
        using CancellationTokenSource stopping = new();

        await job.StartAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal(0, worklist.Reads);
    }

    [Fact]
    public async Task NudgesThatPileUpBeforeThePassWakeItOnce()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), clock: new StillClock());
        using CancellationTokenSource stopping = new();

        job.Nudge();
        job.Nudge();
        job.Nudge();
        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => worklist.Reads >= 1, "the nudges never started a pass");
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal(1, worklist.Reads);
    }

    [Fact]
    public async Task TheLoopDoesNotStartWhenThereIsNowhereToPutThem()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(),
            Settings with { WrittenTo = null },
            new HurriedClock());
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await job.ExecuteTask!.WaitAsync(Eventually.Patience);
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal(0, worklist.Reads);
    }

    [Fact]
    public async Task TheLoopSaysOutLoudWhatThePassLeftBehindAndWhatItCouldNotReach()
    {
        ThumbnailSubject stubborn = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist().Holding(
            stubborn,
            Subject(RecordingOutcome.Complete),
            Subject(RecordingOutcome.Complete, root: Elsewhere),
            Subject(RecordingOutcome.Complete, root: Elsewhere));
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(request =>
                request.Source.Contains(stubborn.Id.Wire, StringComparison.Ordinal)
                    ? throw new InvalidOperationException("the renderer fell over")
                    : ThumbnailRender.Drawn()),
            clock: new HurriedClock(),
            heard: heard);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => heard.Warnings.Count() >= 2, "the loop never said what it left behind");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Contains(
            heard.Warnings,
            said => said.Contains("1 of the 2 recording(s) this pass read", StringComparison.Ordinal));
        Assert.Contains(
            heard.Warnings,
            said => said.Contains("2 recording(s) are waiting for a picture", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a pass counts the recordings of a disk it knows and has set aside apart from the ones under a root nothing tells it where to find")]
    public async Task APassCountsTheRecordingsOfADiskSetAsideApartFromTheOnesUnderARootNothingNames()
    {
        using var disks = new TempTree();
        using ThumbnailJob job = Job(OneOnADiskAwayAndTwoNowhere(), NeverFindsTheSource(), mounts: WithTheShelfAway(disks));

        ThumbnailPass first = await job.RunAsync(Cancel);
        ThumbnailPass setAside = await job.RunAsync(Cancel);

        Assert.Equal((0, 3, 1, 2), (first.Read, first.OutOfReach, first.OnDisksAway, first.UnderRootsNothingNames));
        Assert.Equal((0, 3, 1, 2), (setAside.Read, setAside.OutOfReach, setAside.OnDisksAway, setAside.UnderRootsNothingNames));
    }

    [Fact(DisplayName = "a pass that finds a disk it knows away counts every recording waiting on it as away in that same pass and tries only one of them, on each scheduled pass and not only within the minute the disk is set aside for, and warns of nothing")]
    public async Task APassThatFindsADiskAwayCountsItsRecordingsAsAwayInThatSamePass()
    {
        using var disks = new TempTree();
        HeldWorklist worklist = new HeldWorklist().Holding(
            Subject(RecordingOutcome.Complete, root: Shelf),
            Subject(RecordingOutcome.Complete, root: Shelf),
            Subject(RecordingOutcome.Complete, root: Shelf),
            Subject(RecordingOutcome.Complete, root: Elsewhere));
        HeldRenderer renderer = NeverFindsTheSource();
        HandTurnedClock clock = new(new DateTimeOffset(2026, 8, 26, 4, 30, 0, TimeSpan.Zero));
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(worklist, renderer, clock: clock, heard: heard, mounts: WithTheShelfAway(disks));

        ThumbnailPass first = await job.RunAsync(Cancel);
        clock.Turn(Settings.BetweenPasses);
        ThumbnailPass scheduled = await job.RunAsync(Cancel);

        Assert.True(Settings.BetweenPasses > RecordingSources.SetAsideFor);
        Assert.Equal(
            (0, 4, 3, 1, 0),
            (first.Read, first.OutOfReach, first.OnDisksAway, first.UnderRootsNothingNames, first.LeftForNextTime));
        Assert.Equal(first, scheduled);
        Assert.Equal(2, renderer.Asked.Count);
        Assert.Empty(worklist.Written);
        Assert.Empty(heard.Warnings);
    }

    [Fact(DisplayName = "a pass whose oldest waiting recordings are all on a disk that is away still draws the ones on the disks that are there, as many as one pass takes")]
    public async Task APassStillDrawsForTheDisksThatAreThereWhenTheOldestWaitOnADiskAway()
    {
        using var disks = new TempTree();
        ThumbnailSubject[] onBulk =
        [
            Subject(RecordingOutcome.Complete),
            Subject(RecordingOutcome.Complete),
            Subject(RecordingOutcome.Complete),
        ];
        HeldWorklist worklist = new HeldWorklist().Holding(
            [Subject(RecordingOutcome.Complete, root: Shelf), Subject(RecordingOutcome.Complete, root: Shelf), .. onBulk]);
        HeldRenderer renderer = new(request => request.Source.StartsWith("/srv/bulk/", StringComparison.Ordinal)
            ? ThumbnailRender.Drawn()
            : ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "the recording is not where the ledger says it is"));
        using ThumbnailJob job = Job(worklist, renderer, Settings with { AtMostAPass = 2 }, mounts: WithTheShelfAway(disks));

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal((2, 2, 2, 0), (pass.Read, pass.Drawn, pass.OnDisksAway, pass.LeftForNextTime));
        Assert.Equal(
            [(onBulk[0].Id, ThumbnailState.Ready), (onBulk[1].Id, ThumbnailState.Ready)],
            worklist.Written.Select(written => (written.Id, written.State)));
        Assert.Equal(3, renderer.Asked.Count);
    }

    [Fact(DisplayName = "a recording left for the next time by something other than its disk being away is tried once a pass, however often the pass reads the queue again")]
    public async Task ARecordingLeftForNextTimeIsTriedOnceAPass()
    {
        using var disks = new TempTree();
        ThumbnailSubject stubborn = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist().Holding(stubborn, Subject(RecordingOutcome.Complete, root: Shelf));
        HeldRenderer renderer = new(request => request.Source.StartsWith("/srv/bulk/", StringComparison.Ordinal)
            ? throw new InvalidOperationException("the renderer fell over")
            : ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "the recording is not where the ledger says it is"));
        using ThumbnailJob job = Job(worklist, renderer, mounts: WithTheShelfAway(disks));

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal((1, 1, 1), (pass.Read, pass.LeftForNextTime, pass.OnDisksAway));
        Assert.Equal(2, renderer.Asked.Count);
    }

    [Fact(DisplayName = "the loop warns of nothing while the only recordings it cannot draw wait on a disk it knows and does not find, and says so at information from the first pass on")]
    public async Task TheLoopWarnsOfNothingWhileADiskIsOnlyAway()
    {
        using var disks = new TempTree();
        HeldWorklist worklist = new HeldWorklist().Holding(
            Subject(RecordingOutcome.Complete, root: Shelf),
            Subject(RecordingOutcome.Complete, root: Shelf));
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(
            worklist,
            NeverFindsTheSource(),
            clock: new HurriedClock(),
            heard: heard,
            mounts: WithTheShelfAway(disks));
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => heard.Saying("A thumbnail pass read").Count >= 2, "the loop never passed a second time");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        HeardLine[] ofThePasses = [.. heard.Lines.Where(line => line.Text.Contains("recording(s)", StringComparison.Ordinal)).Take(2)];

        Assert.Empty(heard.Warnings);
        Assert.StartsWith("A thumbnail pass read 0 recording(s)", ofThePasses[0].Text, StringComparison.Ordinal);
        Assert.Equal(LogLevel.Information, ofThePasses[1].Level);
        Assert.StartsWith(
            "2 recording(s) are waiting for a picture under an output root this process knows and does not find now",
            ofThePasses[1].Text,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the loop says of the recordings on a disk it knows and does not find now that the disk is away, at information, and keeps the warning that nothing tells it where to find a root for the recordings that is true of")]
    public async Task TheLoopSaysADiskIsAwayApartFromARootNothingNames()
    {
        using var disks = new TempTree();
        HeldWorklist worklist = OneOnADiskAwayAndTwoNowhere();
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(
            worklist,
            NeverFindsTheSource(),
            clock: new HurriedClock(),
            heard: heard,
            mounts: WithTheShelfAway(disks));
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => worklist.Reads >= 3, "the loop never passed a third time");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        HeardLine away = heard.Saying("this process knows and does not find now")[0];

        Assert.Equal(LogLevel.Information, away.Level);
        Assert.StartsWith("1 recording(s) are waiting for a picture under an output root", away.Text, StringComparison.Ordinal);
        Assert.NotEmpty(heard.Saying("nothing tells this process where to find"));
        Assert.All(
            heard.Saying("nothing tells this process where to find"),
            nowhere => Assert.Equal(
                (LogLevel.Warning, true),
                (nowhere.Level, nowhere.Text.StartsWith("2 recording(s) are waiting for a picture", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task TheLoopSaysNothingOfTheSortWhenEveryRecordingWasSettledAndNoneWereOutOfReach()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), clock: new HurriedClock(), heard: heard);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => worklist.Reads >= 1, "the loop never passed at all");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Empty(heard.Warnings);
        Assert.NotEmpty(heard.Said);
    }

    [Fact]
    public async Task APassThatReadARecordingSaysSoAtInformation()
    {
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete));
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), clock: new HurriedClock(), heard: heard);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(
            () => heard.Said.Any(said => said.Contains("A thumbnail pass read", StringComparison.Ordinal)),
            "the loop never said what a pass read");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Contains(
            heard.Said,
            said => said.StartsWith("Information A thumbnail pass read 1 recording(s)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APassThatFoundNothingToReadSaysSoBelowInformation()
    {
        HeldWorklist worklist = new();
        HeardOf<ThumbnailJob> heard = new();
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), clock: new HurriedClock(), heard: heard);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(
            () => heard.Said.Any(said => said.Contains("A thumbnail pass read", StringComparison.Ordinal)),
            "the loop never said what a pass read");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.All(
            heard.Said.Where(said => said.Contains("A thumbnail pass read", StringComparison.Ordinal)),
            said => Assert.StartsWith("Debug A thumbnail pass read 0 recording(s)", said, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AskingForAPictureAgainDrawsItThereAndThen()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Truncated);
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        Assert.Equal(ThumbnailRemake.Drawn, await job.RemakeAsync(subject.Id, Cancel));

        Assert.Equal([subject.Id], worklist.AskedAgain);
        Assert.Single(renderer.Asked);
        Assert.Equal(ThumbnailState.Ready, Assert.Single(worklist.Written).State);
    }

    [Fact]
    public async Task AskingAgainForARecordingTheLedgerCannotOfferDrawsNothing()
    {
        HeldWorklist worklist = new();
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        Assert.Equal(ThumbnailRemake.NothingToAskAbout, await job.RemakeAsync(RecordingId.New(), Cancel));

        Assert.Empty(renderer.Asked);
        Assert.Empty(worklist.Written);
    }

    [Fact]
    public async Task AskingAgainForARecordingThatFailedStillDrawsNothing()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Failed);
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        Assert.Equal(ThumbnailRemake.Skipped, await job.RemakeAsync(subject.Id, Cancel));

        Assert.Empty(renderer.Asked);
        Assert.Equal(ThumbnailState.Skipped, Assert.Single(worklist.Written).State);
    }

    [Fact]
    public async Task AskingAgainForARecordingUnderARootOutOfReachSaysSoRatherThanFailingIt()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete, root: Elsewhere);
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        HeldRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        Assert.Equal(ThumbnailRemake.OutOfReach, await job.RemakeAsync(subject.Id, Cancel));

        Assert.Empty(renderer.Asked);
        Assert.Empty(worklist.Written);
    }

    [Fact]
    public async Task AskingAgainWithNowhereToPutThemSaysSoBeforeTouchingTheLedger()
    {
        HeldWorklist worklist = new();
        using ThumbnailJob job = Job(worklist, new HeldRenderer(), Settings with { WrittenTo = null });

        Assert.Equal(ThumbnailRemake.NowhereToPutThem, await job.RemakeAsync(RecordingId.New(), Cancel));

        Assert.Empty(worklist.AskedAgain);
    }

    [Fact]
    public async Task AskingAgainForARecordingThatCannotBeDrawnCarriesTheFailureBack()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        using ThumbnailJob job = Job(
            worklist,
            new HeldRenderer(_ => ThumbnailRender.Failed(ThumbnailFault.ProgrammeMissing, "no ffmpeg here")));

        Assert.Equal(ThumbnailRemake.Failed, await job.RemakeAsync(subject.Id, Cancel));

        Assert.Equal(ThumbnailFault.ProgrammeMissing, Assert.Single(worklist.Written).Fault);
    }

    [Fact]
    public async Task AskingAgainWhileAPassIsDrawingTheSameRecordingWaitsForItInsteadOfDrawingAlongside()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        GatedRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        Task<ThumbnailPass> pass = job.RunAsync(Cancel);
        await Eventually.Happens(() => renderer.Asked.Count is 1, "the pass never started drawing");

        Task<ThumbnailRemake> remake = job.RemakeAsync(subject.Id, Cancel);

        Assert.Single(renderer.Asked);
        Assert.False(remake.IsCompleted);

        renderer.Gate.SetResult();

        Assert.Equal(1, (await pass.WaitAsync(Eventually.Patience)).Drawn);
        Assert.Equal(ThumbnailRemake.Drawn, await remake.WaitAsync(Eventually.Patience));
        Assert.Equal(2, renderer.Asked.Count);
        Assert.Equal(1, renderer.MostAtOnce);
        Assert.All(renderer.Asked, asked => Assert.Equal($"/srv/pictures/{subject.Id.Wire}.jpg", asked.Destination));
    }

    [Fact]
    public async Task TwoRequestsToDrawTheSameRecordingAgainAreDrawnOneAfterTheOther()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete);
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        GatedRenderer renderer = new();
        using ThumbnailJob job = Job(worklist, renderer);

        Task<ThumbnailRemake> first = job.RemakeAsync(subject.Id, Cancel);
        Task<ThumbnailRemake> second = job.RemakeAsync(subject.Id, Cancel);

        Assert.Single(renderer.Asked);

        renderer.Gate.SetResult();

        Assert.Equal(ThumbnailRemake.Drawn, await first.WaitAsync(Eventually.Patience));
        Assert.Equal(ThumbnailRemake.Drawn, await second.WaitAsync(Eventually.Patience));
        Assert.Equal(1, renderer.MostAtOnce);
    }

    [Theory(DisplayName = "a recording the renderer does not find on a found disk the driver does not name or does not answer for is not failed: nothing is written, it is asked for again on the next pass, and for a minute the recordings of that disk are left for the ones of other roots")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordingNotFoundOnADiskTheDriverDoesNotVouchForIsNotFailed(bool answered)
    {
        using var disks = new TempTree();
        disks.Holding("shelf-a/carina/another-disks.m2ts", 7);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, "/srv/bulk"), new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = _ => answered ? OutputRootSecondLook.Unseen : OutputRootSecondLook.Unanswered;
        HeldWorklist worklist = new HeldWorklist().Holding(Subject(RecordingOutcome.Complete, root: Shelf));
        HeldRenderer renderer = new(_ => ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "the recording is not where the ledger says it is"));
        HandTurnedClock clock = new(new DateTimeOffset(2026, 8, 26, 4, 30, 0, TimeSpan.Zero));
        using ThumbnailJob job = Job(worklist, renderer, clock: clock, mounts: mounts);

        ThumbnailPass first = await job.RunAsync(Cancel);
        ThumbnailPass setAside = await job.RunAsync(Cancel);
        clock.Turn(RecordingSources.SetAsideFor);
        ThumbnailPass again = await job.RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal((0, 0, 0, 1), (first.Read, first.Drawn, first.Failed, first.OutOfReach));
        Assert.Equal((0, 1), (setAside.Read, setAside.OutOfReach));
        Assert.Equal((0, 0, 0, 1), (again.Read, again.Drawn, again.Failed, again.OutOfReach));
        Assert.Equal(2, renderer.Asked.Count);
    }

    [Fact(DisplayName = "a recording the renderer does not find where the table held its disk is drawn from the folder the driver now names")]
    public async Task ARecordingIsDrawnFromTheFolderTheDriverNowNames()
    {
        using var disks = new TempTree();
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete, root: Shelf);
        disks.Holding("shelf-a/carina/another-disks.m2ts", 7).Holding("shelf-b/carina/" + subject.FileName.Value, 7);
        string movedTo = Path.Combine(disks.Under("shelf-b", "carina"), subject.FileName.Value);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(disks.Under("shelf-b", "carina"));
        HeldWorklist worklist = new HeldWorklist().Holding(subject);
        HeldRenderer renderer = new(request => request.Source == movedTo
            ? ThumbnailRender.Drawn()
            : ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "the recording is not where the ledger says it is"));
        using ThumbnailJob job = Job(worklist, renderer, mounts: mounts);

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal(ThumbnailState.Ready, Assert.Single(worklist.Written).State);
        Assert.Equal((1, 1, 0), (pass.Read, pass.Drawn, pass.Failed));
        Assert.Equal(movedTo, renderer.Asked.Last().Source);
    }

    [Fact(DisplayName = "a recording the renderer does not find on a disk that is there, or under a root nobody is asked about as beside an older driver, is failed as it always was")]
    public async Task ARecordingNotFoundOnADiskThatIsThereIsFailed()
    {
        using var disks = new TempTree();
        disks.Holding("shelf-a/carina/another.m2ts", 7).Holding("bulk/another.m2ts", 7);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, disks.Under("bulk")), new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = root => root.Equals(Shelf)
            ? OutputRootSecondLook.Seen(disks.Under("shelf-a", "carina"))
            : OutputRootSecondLook.NotAsked(mounts.WhereIs(root));
        HeldWorklist worklist = new HeldWorklist().Holding(
            Subject(RecordingOutcome.Complete, root: Shelf),
            Subject(RecordingOutcome.Complete, root: Bulk));
        HeldRenderer renderer = new(_ => ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "the recording is not where the ledger says it is"));
        using ThumbnailJob job = Job(worklist, renderer, mounts: mounts);

        ThumbnailPass pass = await job.RunAsync(Cancel);

        Assert.Equal(2, pass.Failed);
        Assert.All(worklist.Written, written => Assert.Equal((ThumbnailState.Failed, ThumbnailFault.SourceOutOfReach), (written.State, written.Fault)));
    }

    [Fact(DisplayName = "a recording is marked as being read while its picture is drawn, and no longer once the pass has gone by")]
    public async Task ARecordingIsMarkedAsBeingReadWhileItsPictureIsDrawn()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, "/srv/bulk"));
        List<bool> markedWhileDrawing = [];
        HeldRenderer renderer = new(_ =>
        {
            markedWhileDrawing.Add(mounts.Reads.IsBeingRead(subject.Id));

            return ThumbnailRender.Drawn();
        });
        using ThumbnailJob job = Job(new HeldWorklist().Holding(subject), renderer, mounts: mounts);

        await job.RunAsync(Cancel);

        Assert.Equal([true], markedWhileDrawing);
        Assert.False(mounts.Reads.IsBeingRead(subject.Id));
    }

    [Fact(DisplayName = "a recording moved after its row was read is drawn from the disk it is on now")]
    public async Task ARecordingMovedAfterItsRowWasReadIsDrawnFromWhereItIsNow()
    {
        ThumbnailSubject subject = Subject(RecordingOutcome.Complete, root: Bulk);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, "/srv/bulk"), new StorageRootPath(Shelf, "/srv/shelf-a"));
        mounts.Reads.Moved(subject.Id, Bulk, Shelf);
        HeldRenderer renderer = new(_ => ThumbnailRender.Drawn());
        using ThumbnailJob job = Job(new HeldWorklist().Holding(subject), renderer, mounts: mounts);

        await job.RunAsync(Cancel);

        Assert.Equal(Path.Combine("/srv/shelf-a", subject.FileName.Value), Assert.Single(renderer.Asked).Source);
    }

    private static ThumbnailSettings Settings { get; } = new()
    {
        WrittenTo = "/srv/pictures",
        Programme = "ffmpeg",
    };

    private static ThumbnailSubject Subject(
        RecordingOutcome outcome,
        TimeSpan? written = null,
        OutputRoot? root = null)
    {
        RecordingId id = RecordingId.New();

        return new ThumbnailSubject(
            id,
            root ?? Bulk,
            RecordingFileName.For(id, ".m2ts"),
            new ServiceId(1032),
            outcome,
            written ?? TimeSpan.FromHours(2));
    }

    private static HeldWorklist OneOnADiskAwayAndTwoNowhere()
        => new HeldWorklist().Holding(
            Subject(RecordingOutcome.Complete, root: Shelf),
            Subject(RecordingOutcome.Complete, root: Elsewhere),
            Subject(RecordingOutcome.Complete, root: Elsewhere));

    private static HeldRenderer NeverFindsTheSource()
        => new(_ => ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "the recording is not where the ledger says it is"));

    private static HeldOutputRootMounts WithTheShelfAway(TempTree disks)
    {
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, "/srv/bulk"), new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = _ => OutputRootSecondLook.Unseen;

        return mounts;
    }

    private static ThumbnailJob Job(
        HeldWorklist worklist,
        IThumbnailRenderer renderer,
        ThumbnailSettings? settings = null,
        TimeProvider? clock = null,
        ILogger<ThumbnailJob>? heard = null,
        IOutputRootMounts? mounts = null)
    {
        var services = new ServiceCollection();
        services.AddScoped<IThumbnailWorklist>(_ => worklist);
        IOutputRootMounts known = mounts
            ?? new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Bulk, "/srv/bulk")] });
        TimeProvider told = clock ?? new StoppedClock(new DateTime(2026, 8, 26, 4, 30, 0, DateTimeKind.Utc));

        return new ThumbnailJob(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            renderer,
            settings ?? Settings,
            known,
            new RecordingSources(known, new BoundedDiskReads(TimeProvider.System), told),
            told,
            heard ?? NullLogger<ThumbnailJob>.Instance);
    }
}

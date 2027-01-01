using System.Collections.Concurrent;

using Carina.Domain.Captions;
using Carina.Domain.Channels;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Captions;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Captions;

[Trait("Category", "Unit")]
public sealed class CaptionJobTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly OutputRoot Elsewhere = new("elsewhere");

    private static readonly OutputRoot Spare = new("spare");

    private static readonly ServiceId Service = new(1040);

    private readonly string recordings = Directory.CreateTempSubdirectory("carina-caption-recordings-").FullName;

    private readonly string shelved = Path.Combine(Directory.CreateTempSubdirectory("carina-caption-shelf-").FullName, "captions");

    private readonly HeldCaptionWorklist worklist = new();

    private readonly HeldTranscriber transcriber = new();

    private readonly HeldWatching watching = new();

    private readonly RecordingAppEvents events = new();

    private readonly HeldArtefactCaptioning captioning = new();

    private readonly RecordingReadTurn turn = new();

    private readonly WrittenLines lines = new();

    private DateTime? reservationStartsAt;

    public void Dispose()
    {
        turn.Dispose();
        Directory.Delete(recordings, recursive: true);
        Directory.Delete(Path.GetDirectoryName(shelved)!, recursive: true);
    }

    [Fact]
    public async Task BrPd016TheCaptionsTakenAreKeptOnTheShelfAndTheRecordingSaysHowManyChangesThereAre()
    {
        CaptionSubject subject = Recorded();
        transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(3));

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, CaptionState.Ready, (int?)3)], worklist.Written);
        Assert.Equal(3, (await new CaptionShelf(Settings()).ReadAsync(subject.Id, Cancel))!.Cues.Count);
        Assert.Equal([(Path.Combine(recordings, subject.FileName.Value), Service)], transcriber.Asked);
        Assert.Equal((1, 1, 0, 0), (pass.Read, pass.Kept, pass.Absent, pass.Failed));
        Assert.Equal(["recordings"], events.Signalled);
    }

    [Fact(DisplayName = "BR-BS-001: the captions are taken in the turn shared with the data broadcast, so that no two recordings are read through side by side")]
    public async Task TheCaptionsAreTakenInTheTurnSharedWithTheDataBroadcast()
    {
        Recorded();
        bool heldMeanwhile = false;
        transcriber.Answer = _ =>
        {
            heldMeanwhile = turn.Held;

            return CaptionTranscription.Transcribed(Record(1));
        };

        await Job().RunAsync(Cancel);

        Assert.True(heldMeanwhile);
        Assert.False(turn.Held);
    }

    [Fact(DisplayName = "BR-BS-001: something that starts being recorded while the caption pass waits for its turn stops it before anything is read, and the turn is given back")]
    public async Task SomethingRecordedWhileThePassWaitsForItsTurnStopsIt()
    {
        Recorded();
        IDisposable dataBroadcast = await turn.TakeAsync(Cancel);

        Task<CaptionPass> waiting = Job().RunAsync(Cancel);
        worklist.BeingRecorded = true;
        dataBroadcast.Dispose();
        CaptionPass pass = await waiting;

        Assert.True(pass.Yielded);
        Assert.Empty(transcriber.Asked);
        Assert.Empty(worklist.Written);
        Assert.False(turn.Held);
    }

    [Fact]
    public async Task BrPd016AServiceWithNoCaptionStreamHasNoCaptionsAndAnythingKeptBeforeGoes()
    {
        CaptionSubject subject = Recorded();
        await new CaptionShelf(Settings()).KeepAsync(subject.Id, Record(1), Cancel);
        transcriber.Answer = _ => CaptionTranscription.WithoutACaptionStream("matches no streams");

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, CaptionState.Absent, (int?)null)], worklist.Written);
        Assert.False(new CaptionShelf(Settings()).Holds(subject.Id));
        Assert.Equal(1, pass.Absent);
    }

    [Fact]
    public async Task BrPd016ARecordingWhoseCaptionsShowedNothingHasNoCaptions()
    {
        CaptionSubject subject = Recorded();
        transcriber.Answer = _ => CaptionTranscription.NothingShown();

        await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, CaptionState.Absent, (int?)null)], worklist.Written);
    }

    [Fact]
    public async Task BrPd016ARecordingWhoseFileIsNotOnTheDiskHasNoCaptionsAndNothingIsRun()
    {
        Recorded();
        CaptionSubject gone = Subject();
        worklist.Awaiting.Add(gone);
        transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(1));

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Contains((gone.Id, CaptionState.Absent, (int?)null), worklist.Written);
        Assert.DoesNotContain(transcriber.Asked, asked => asked.Source.Contains(gone.Id.Wire, StringComparison.Ordinal));
        Assert.Equal(1, pass.Absent);
    }

    [Fact]
    public async Task AFileMissingFromARootThatHoldsNothingAtAllKeepsItsPlaceBecauseThatIsWhatALostMountLooksLike()
    {
        CaptionSubject gone = Subject();
        worklist.Awaiting.Add(gone);

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal((0, 0, 1), (pass.Read, pass.Settled, pass.OutOfReach));
        Assert.Empty(events.Signalled);
    }

    [Theory]
    [InlineData(CaptionFault.Refused)]
    [InlineData(CaptionFault.TimedOut)]
    [InlineData(CaptionFault.ClockUnread)]
    public async Task BrPd016ATranscriptionThatFailedIsCountedAsAFailureAndNothingIsKept(CaptionFault fault)
    {
        CaptionSubject subject = Recorded();
        transcriber.Answer = _ => CaptionTranscription.Failed(fault, "it fell over");

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, CaptionState.Failed, (int?)null)], worklist.Written);
        Assert.False(Directory.Exists(shelved));
        Assert.Equal(1, pass.Failed);
    }

    [Fact]
    public async Task BrPd016ARecordThatCannotBeWrittenIsAFailure()
    {
        CaptionSubject subject = Recorded();
        Directory.CreateDirectory(Path.Combine(shelved, subject.Id.Wire + CaptionSettings.Extension, "in-the-way"));
        transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(2));

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, CaptionState.Failed, (int?)null)], worklist.Written);
        Assert.Equal(1, pass.Failed);
    }

    [Fact(DisplayName = "a first taking that throws is one error that carries what was thrown and names the recording, after the failure is written down")]
    public async Task AFirstTakingThatThrowsIsOneErrorThatCarriesWhatWasThrown()
    {
        CaptionSubject subject = Recorded();
        InvalidOperationException thrown = new("the transcriber fell over");
        transcriber.Answer = _ => throw thrown;

        await Job().RunAsync(Cancel);

        WrittenLine told = Assert.Single(lines.At(LogLevel.Error));
        Assert.Same(thrown, told.Thrown);
        Assert.Equal(subject.Id.Wire, told.Only("Recording"));
        Assert.StartsWith("Taking the captions of recording", told.Text, StringComparison.Ordinal);
        Assert.Equal([(subject.Id, CaptionState.Failed, (int?)null)], worklist.Written);
    }

    [Fact(DisplayName = "a retake that throws is a warning that carries what was thrown, and one that only drew nothing carries none")]
    public async Task ARetakeThatThrowsIsAWarningThatCarriesWhatWasThrown()
    {
        CaptionSubject nothing = Retakable();
        CaptionSubject throwing = Retakable();
        IOException thrown = new("the disk went away");
        transcriber.Answer = source => source.Contains(throwing.FileName.Value, StringComparison.Ordinal)
            ? throw thrown
            : CaptionTranscription.NothingShown();

        await Job().RunAsync(Cancel);

        IReadOnlyList<WrittenLine> told = lines.Saying("could not be taken again for their text");
        Assert.Equal([LogLevel.Warning, LogLevel.Warning], told.Select(line => line.Level));
        WrittenLine threw = Assert.Single(told, line => line.Only("Recording") == throwing.Id.Wire);
        Assert.Same(thrown, threw.Thrown);
        Assert.Equal(("it threw IOException", 1, CaptionSettings.TriesAtMost), (threw.Only("Why"), (int)threw.Value("Failed")!, (int)threw.Value("Most")!));
        Assert.Null(Assert.Single(told, line => line.Only("Recording") == nothing.Id.Wire).Thrown);
        Assert.Empty(lines.At(LogLevel.Error));
    }

    [Fact(DisplayName = "a root that holds nothing is a warning once however many recordings wait under it and however many passes go by, and one line says when it holds files again")]
    public async Task ARootThatHoldsNothingIsSaidOnceAndOnceMoreWhenItHoldsFilesAgain()
    {
        CaptionSubject first = Subject();
        CaptionSubject second = Subject();
        worklist.Awaiting.Add(first);
        worklist.Awaiting.Add(second);
        CaptionJob job = Job();

        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);

        WrittenLine lost = Assert.Single(lines.At(LogLevel.Warning));
        Assert.Null(lost.Thrown);
        Assert.Equal((Bulk.Value, first.Id.Wire), (lost.Only("Root"), lost.Only("Recording")));
        Assert.Contains("holds nothing at all", lost.Text, StringComparison.Ordinal);
        Assert.Single(lines.At(LogLevel.Debug), line => line.Text.Contains("holds nothing at all", StringComparison.Ordinal));
        Assert.Empty(lines.Saying("holds files again"));

        File.WriteAllBytes(Path.Combine(recordings, first.FileName.Value), new byte[16]);
        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);

        WrittenLine back = Assert.Single(lines.Saying("holds files again"));
        Assert.Equal((LogLevel.Information, Bulk.Value), (back.Level, back.Only("Root")));
        Assert.Single(lines.At(LogLevel.Warning));
    }

    [Fact(DisplayName = "a root that comes back without ever having been said to be lost says nothing about coming back")]
    public async Task ARootNeverSaidToBeLostSaysNothingAboutComingBack()
    {
        Recorded();

        await Job().RunAsync(Cancel);

        Assert.Empty(lines.Saying("holds files again"));
    }

    [Fact(DisplayName = "a root that cannot be read is a warning that says so and carries what went wrong, not one that says its mount has gone")]
    public async Task ARootThatCannotBeReadSaysSoWithWhatWentWrong()
    {
        CaptionSubject subject = Subject();
        worklist.Awaiting.Add(subject);

        await Job(mountedAt: Path.Combine(recordings, "not-there")).RunAsync(Cancel);

        WrittenLine told = Assert.Single(lines.At(LogLevel.Warning));
        Assert.IsType<DirectoryNotFoundException>(told.Thrown);
        Assert.Equal((Bulk.Value, subject.Id.Wire), (told.Only("Root"), told.Only("Recording")));
        Assert.Contains("could not be read", told.Text, StringComparison.Ordinal);
        Assert.Empty(worklist.Written);
    }

    [Fact(DisplayName = "what a pass read is said at Information when it changes or settles something, and only at Debug while the same numbers repeat")]
    public async Task WhatAPassReadIsSaidWhenItChanges()
    {
        worklist.Awaiting.Add(Subject());
        CaptionJob job = Job();

        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);

        Assert.Equal(
            [LogLevel.Information, LogLevel.Debug, LogLevel.Debug],
            lines.Starting("A caption pass read").Select(line => line.Level));

        Recorded();
        await job.RunAsync(Cancel);

        WrittenLine settled = lines.Starting("A caption pass read")[^1];
        Assert.Equal((LogLevel.Information, 2, 2), (settled.Level, (int)settled.Value("Read")!, (int)settled.Value("Absent")!));
    }

    [Fact(DisplayName = "a pass that gave way to somebody watching says so only at Debug")]
    public async Task APassThatGaveWaySaysSoOnlyAtDebug()
    {
        Recorded();
        Recorded();
        transcriber.Answer = _ =>
        {
            watching.Anyone = true;

            return CaptionTranscription.NothingShown();
        };

        await Job().RunAsync(Cancel);

        WrittenLine gaveWay = Assert.Single(lines.Starting("The caption pass stopped"));
        Assert.Equal((LogLevel.Debug, 1), (gaveWay.Level, (int)gaveWay.Value("Left")!));
    }

    [Fact]
    public async Task BrPd016NothingIsStartedWhileSomebodyIsWatching()
    {
        Recorded();
        watching.Anyone = true;

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(transcriber.Asked);
        Assert.True(pass.Yielded);
        Assert.Equal(1, pass.LeftForNextTime);
    }

    [Fact]
    public async Task BrPd016NothingIsStartedWhileSomethingIsBeingRecorded()
    {
        Recorded();
        worklist.BeingRecorded = true;

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(transcriber.Asked);
        Assert.True(pass.Yielded);
    }

    [Fact(DisplayName = "BR-BS-001: captions are not taken while a reservation starts within thirty minutes, as the data broadcast is not")]
    public async Task NothingIsStartedWhileAReservationStartsWithinThirtyMinutes()
    {
        Recorded();
        reservationStartsAt = DateTime.UtcNow.AddMinutes(20);

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(transcriber.Asked);
        Assert.True(pass.Yielded);
    }

    [Fact]
    public async Task BrPd016APassAsksAgainBeforeEachRecordingAndStopsOnceSomebodyStartsWatching()
    {
        Recorded();
        Recorded();
        transcriber.Answer = _ =>
        {
            watching.Anyone = true;

            return CaptionTranscription.NothingShown();
        };

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Single(transcriber.Asked);
        Assert.Equal((2, 1, 1), (pass.Read, pass.Settled, pass.LeftForNextTime));
        Assert.True(pass.Yielded);
    }

    [Fact]
    public async Task APassTakesNoMoreThanItIsAllowedAndOnlyWhatIsWithinReach()
    {
        worklist.Awaiting.Add(Subject(Elsewhere));
        Recorded();

        await Job(Settings() with { AtMostAPass = 2 }).RunAsync(Cancel);

        Assert.Equal(2, worklist.AskedFor);
        Assert.Equal([Bulk], worklist.AskedWithin);
    }

    [Fact]
    public async Task ARecordingUnderARootThisProcessCannotFindKeepsItsPlace()
    {
        worklist.Awaiting.Add(Subject(Elsewhere));

        CaptionPass pass = await new CaptionJob(
            Scopes(),
            transcriber,
            new CaptionShelf(Settings()),
            Settings(),
            Both(),
            new RecordingSources(Both(), new BoundedDiskReads(TimeProvider.System), TimeProvider.System),
            turn,
            events,
            TimeProvider.System,
            NullLogger<CaptionJob>.Instance).RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal((0, 1), (pass.Read, pass.OutOfReach));
    }

    [Fact(DisplayName = "a recording handed over under a root nothing says where to find is not read, keeps its place and is one warning that names the root and the recording")]
    public async Task ARecordingHandedOverUnderARootNothingSaysWhereToFindKeepsItsPlace()
    {
        CaptionSubject subject = Subject(Elsewhere);
        File.WriteAllBytes(Path.Combine(recordings, subject.FileName.Value), new byte[16]);
        worklist.Awaiting.Add(subject);
        worklist.HandsOverWhatIsOutOfReach = true;

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(transcriber.Asked);
        Assert.Empty(worklist.Written);
        Assert.Equal((1, 0, 1), (pass.Read, pass.Settled, pass.LeftForNextTime));
        WrittenLine told = Assert.Single(lines.At(LogLevel.Warning));
        Assert.Equal((Elsewhere.Value, subject.Id.Wire), (told.Only("Root"), told.Only("Recording")));
        Assert.Contains("nothing tells this process where it is mounted", told.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithNowhereToKeepThemNoPassIsRun()
    {
        Recorded();

        CaptionPass pass = await Job(new CaptionSettings()).RunAsync(Cancel);

        Assert.True(pass.NowhereToKeepThem);
        Assert.Equal(0, worklist.Reads);
    }

    [Fact]
    public async Task OnlyOnePassRunsAtATime()
    {
        Recorded();
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        worklist.Gate = gate;
        CaptionJob job = Job();

        Task<CaptionPass> first = job.RunAsync(Cancel);
        CaptionPass second = await job.RunAsync(Cancel);
        gate.SetResult();
        await first;

        Assert.True(second.AlreadyRunning);
        Assert.Equal(1, worklist.Reads);
    }

    [Fact]
    public async Task BrPd016ATranscriberThatThrowsCountsAsAFailureSoItIsNotTriedForeverAndTheRestOfThePassGoesOn()
    {
        CaptionSubject first = Recorded();
        CaptionSubject second = Recorded();
        int asked = 0;
        transcriber.Answer = _ => Interlocked.Increment(ref asked) is 1
            ? throw new InvalidOperationException("the transcriber fell over")
            : CaptionTranscription.NothingShown();

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(first.Id, CaptionState.Failed, (int?)null), (second.Id, CaptionState.Absent, (int?)null)], worklist.Written);
        Assert.Equal((2, 2, 1), (pass.Read, pass.Settled, pass.Failed));
    }

    [Fact]
    public async Task ARecordingThatGoesWhileItsCaptionsAreTakenLeavesNoRecordBehind()
    {
        CaptionSubject subject = Recorded();
        worklist.Gone.Add(subject.Id);
        transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(2));

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.False(new CaptionShelf(Settings()).Holds(subject.Id));
        Assert.Empty(worklist.Written);
        Assert.Equal(0, pass.Settled);
    }

    [Fact]
    public async Task BrPd016ARecordingThatSaysItsCaptionsAreReadyWithNoRecordOnTheShelfIsPutBackToBeTakenAgain()
    {
        RecordingId lost = RecordingId.New();
        RecordingId kept = RecordingId.New();
        await new CaptionShelf(Settings()).KeepAsync(kept, Record(1), Cancel);
        worklist.Ready.AddRange([lost, kept]);

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(lost, CaptionState.Pending, (int?)null)], worklist.Written);
        Assert.Equal(1, pass.Requeued);
        Assert.Equal(["recordings"], events.Signalled);
    }

    [Fact]
    public async Task ARecordingThatGoesBeforeItIsPutBackIsPassedOverAndThePassGoesOn()
    {
        RecordingId gone = RecordingId.New();
        worklist.Ready.Add(gone);
        worklist.Gone.Add(gone);
        CaptionSubject subject = Recorded();

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal(0, pass.Requeued);
        Assert.Equal([(subject.Id, CaptionState.Absent, (int?)null)], worklist.Written);
    }

    [Fact]
    public async Task WithNothingOnTheShelfAtAllEveryReadyRecordingIsPutBack()
    {
        RecordingId first = RecordingId.New();
        RecordingId second = RecordingId.New();
        worklist.Ready.AddRange([first, second]);

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal(2, pass.Requeued);
        Assert.All(worklist.Written, written => Assert.Equal(CaptionState.Pending, written.State));
    }

    [Fact]
    public async Task BrPd016ARecordKeptBeforeTheTextWasTakenIsTakenAgainWhileTheRecordingStaysReady()
    {
        CaptionSubject subject = Retakable();
        transcriber.Answer = _ => CaptionTranscription.Transcribed(
            new CaptionRecord(1440, 1080, TimeSpan.FromSeconds(2), Record(2).Cues, [new CaptionLine(0, "字")]));

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, CaptionState.Ready, (int?)2)], worklist.Written);
        Assert.Equal([new CaptionLine(0, "字")], (await new CaptionShelf(Settings()).ReadAsync(subject.Id, Cancel))!.Lines);
        Assert.Equal((1, 1, 1, 0), (pass.Read, pass.Kept, pass.Retaken, pass.Requeued));
        Assert.Empty(new CaptionShelf(Settings()).Textless());
    }

    [Fact]
    public async Task BrPd016RecordingsWaitingForCaptionsComeBeforeThoseTakenAgainForTheirText()
    {
        CaptionSubject waiting = Recorded();
        CaptionSubject textless = Retakable();
        transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(1));

        CaptionPass pass = await Job(Settings() with { AtMostAPass = 1 }).RunAsync(Cancel);

        Assert.Equal([waiting.Id], worklist.Written.Select(written => written.Id));
        Assert.Equal(0, pass.Retaken);
        Assert.Contains(textless.Id.Wire, new CaptionShelf(Settings()).Textless());
    }

    [Fact]
    public async Task BrPd016NothingIsTakenAgainForItsTextWhileSomebodyIsWatching()
    {
        Retakable();
        watching.Anyone = true;

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Empty(transcriber.Asked);
        Assert.True(pass.Yielded);
    }

    [Fact]
    public async Task BrPd016ARecordThatCarriesItsTextIsNotTakenAgain()
    {
        CaptionSubject subject = Subject();
        await new CaptionShelf(Settings()).KeepAsync(subject.Id, new CaptionRecord(1440, 1080, TimeSpan.Zero, [], []), Cancel);
        worklist.Ready.Add(subject.Id);
        worklist.Retakable.Add(subject);

        CaptionPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(transcriber.Asked);
        Assert.Equal(0, pass.Read);
    }

    [Fact]
    public async Task BrPd016ARetakeThatFailsLeavesTheRecordKeptBeforeAndTheRecordingReadyAndIsTriedThreeTimes()
    {
        CaptionSubject subject = Retakable();
        transcriber.Answer = _ => CaptionTranscription.Failed(CaptionFault.TimedOut, "it took too long");
        CaptionJob job = Job();

        CaptionPass first = await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal(3, transcriber.Asked.Count);
        Assert.Equal((1, 0, 0, 1), (first.Read, first.Settled, first.Failed, first.LeftForNextTime));
        Assert.Single((await new CaptionShelf(Settings()).ReadAsync(subject.Id, Cancel))!.Cues);
        Assert.Contains(subject.Id.Wire, new CaptionShelf(Settings()).Textless());
    }

    [Fact]
    public async Task BrPd016ARetakeThatDrawsNothingOrThrowsLeavesTheRecordAsItWas()
    {
        CaptionSubject nothing = Retakable();
        CaptionSubject throwing = Retakable();
        transcriber.Answer = source => source.Contains(throwing.FileName.Value, StringComparison.Ordinal)
            ? throw new IOException("the disk went away")
            : CaptionTranscription.NothingShown();

        await Job().RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal(2, new CaptionShelf(Settings()).Textless().Count);
        Assert.True(new CaptionShelf(Settings()).Holds(nothing.Id));
    }

    [Fact]
    public async Task BrEd2019AfterTheCaptionsAreTakenThePassPutsTextTracksIntoArtefactsAskingWhetherItIsBusyBeforeEach()
    {
        Recorded();
        transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(1));

        await Job().RunAsync(Cancel);
        watching.Anyone = true;
        bool busyThen = await captioning.Busy!(Cancel);

        Assert.Equal(Settings().AtMostAPass, captioning.AskedFor);
        Assert.Single(transcriber.Asked);
        Assert.True(busyThen);
    }

    [Fact]
    public async Task BrEd2019APassThatStoppedForSomebodyWatchingPutsNoTextTrackIntoAnything()
    {
        Recorded();
        watching.Anyone = true;

        await Job().RunAsync(Cancel);

        Assert.Null(captioning.AskedFor);
    }

    [Fact(DisplayName = "a root that held nothing and then cannot be read is a warning anew that carries what went wrong, and only Debug while that lasts")]
    public async Task ARootLostForAnotherReasonThanBeforeIsAWarningAnew()
    {
        string mount = Directory.CreateDirectory(Path.Combine(recordings, "mount")).FullName;
        worklist.Awaiting.Add(Subject());
        CaptionJob job = Job(mountedAt: mount);

        await job.RunAsync(Cancel);
        Directory.Delete(mount);
        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);

        IReadOnlyList<WrittenLine> told = [.. lines.Everything.Where(line => line.Only("Root") == Bulk.Value)];
        Assert.Equal([LogLevel.Warning, LogLevel.Warning, LogLevel.Debug], told.Select(line => line.Level));
        Assert.Equal(
            [null, typeof(DirectoryNotFoundException), typeof(DirectoryNotFoundException)],
            told.Select(line => line.Thrown?.GetType()));
        Assert.Contains("holds nothing at all", told[0].Text, StringComparison.Ordinal);
        Assert.Contains("could not be read", told[1].Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a first taking that throws is still one error that carries what was thrown and names the recording when writing the failure down throws as well")]
    public async Task AFirstTakingThatThrowsIsStillSaidWhenWritingTheFailureDownThrows()
    {
        CaptionSubject subject = Recorded();
        InvalidOperationException thrown = new("the transcriber fell over");
        TimeoutException unwritten = new("the ledger did not answer");
        transcriber.Answer = _ => throw thrown;
        worklist.CannotBeWritten = unwritten;

        TimeoutException surfaced = await Assert.ThrowsAsync<TimeoutException>(() => Job().RunAsync(Cancel));

        Assert.Same(unwritten, surfaced);
        WrittenLine told = Assert.Single(lines.At(LogLevel.Error));
        Assert.Same(thrown, told.Thrown);
        Assert.Equal(subject.Id.Wire, told.Only("Recording"));
        Assert.StartsWith("Taking the captions of recording", told.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a recording missing from a found disk the driver does not name or does not answer for keeps its place, though another disk's files sit in the folder last held for it, and nothing is written about it")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordingMissingFromADiskTheDriverDoesNotVouchForKeepsItsPlace(bool answered)
    {
        File.WriteAllBytes(Path.Combine(recordings, "another-disks.ts"), new byte[16]);
        worklist.Awaiting.Add(Subject());
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, recordings));
        mounts.SecondLook = _ => answered ? OutputRootSecondLook.Unseen : OutputRootSecondLook.Unanswered;

        CaptionPass first = await Job(mounts: mounts).RunAsync(Cancel);
        CaptionPass again = await Job(mounts: mounts).RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Empty(transcriber.Asked);
        Assert.Equal((0, 0, 1), (first.Read, first.Settled, first.OutOfReach));
        Assert.Equal((0, 0, 1), (again.Read, again.Settled, again.OutOfReach));
    }

    [Theory(DisplayName = "a pass that finds a disk it knows away tries only one of its recordings, counts every recording waiting on it as away in that same pass and warns of nothing, on each scheduled pass and not only within the minute the disk is set aside for")]
    [InlineData(FolderOfADiskAway.Missing)]
    [InlineData(FolderOfADiskAway.Empty)]
    [InlineData(FolderOfADiskAway.HoldingAnotherDisksFiles)]
    public async Task APassThatFindsADiskAwayTriesOneOfItsRecordingsAndCountsThemAll(FolderOfADiskAway folder)
    {
        using var disks = new TempTree();
        HeldOutputRootMounts mounts = WithTheSpareDiskAway(disks, folder);
        HandTurnedClock clock = new();
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare), Subject(Spare)]);
        CaptionJob job = Job(mounts: mounts, clock: clock);

        CaptionPass first = await job.RunAsync(Cancel);
        int triedAtFirst = lines.Saying("is not within reach of this process").Count;
        clock.Turn(Settings().BetweenPasses);
        CaptionPass scheduled = await job.RunAsync(Cancel);

        Assert.True(Settings().BetweenPasses > RecordingSources.SetAsideFor);
        Assert.Equal((0, 3, 0), (first.Read, first.OutOfReach, first.LeftForNextTime));
        Assert.Equal(first, scheduled);
        Assert.Equal(1, triedAtFirst);
        Assert.Equal(
            [LogLevel.Information, LogLevel.Information],
            lines.Saying("is not within reach of this process").Select(line => line.Level));
        Assert.Equal([Spare, Spare], mounts.LookedAgainAt);
        Assert.Empty(lines.At(LogLevel.Warning));
        Assert.Empty(worklist.Written);
        Assert.Empty(transcriber.Asked);
    }

    [Theory(DisplayName = "a pass whose newest waiting recordings are all on a disk that is away still takes the captions of those on the disks that are there, as many as one pass takes")]
    [InlineData(FolderOfADiskAway.Missing)]
    [InlineData(FolderOfADiskAway.Empty)]
    [InlineData(FolderOfADiskAway.HoldingAnotherDisksFiles)]
    public async Task APassStillReadsTheDisksThatAreThereWhenTheNewestWaitOnADiskAway(FolderOfADiskAway folder)
    {
        using var disks = new TempTree();
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);
        CaptionSubject[] there = [Recorded(), Recorded(), Recorded()];

        CaptionPass pass = await Job(Settings() with { AtMostAPass = 2 }, mounts: WithTheSpareDiskAway(disks, folder)).RunAsync(Cancel);

        Assert.Equal((2, 2, 2, 0), (pass.Read, pass.Absent, pass.OutOfReach, pass.LeftForNextTime));
        Assert.Equal([there[0].Id, there[1].Id], worklist.Written.Select(written => written.Id));
        Assert.Equal(2, transcriber.Asked.Count);
    }

    [Fact(DisplayName = "a configured root whose mount has gone takes one try of a pass and leaves the rest of the pass to the roots that are there")]
    public async Task AConfiguredRootWhoseMountHasGoneTakesOneTryOfAPass()
    {
        using var disks = new TempTree();
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, recordings), new StorageRootPath(Spare, disks.Root));
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);
        CaptionSubject there = Recorded();

        CaptionPass pass = await Job(Settings() with { AtMostAPass = 2 }, mounts: mounts).RunAsync(Cancel);

        Assert.Equal((1, 1, 2), (pass.Read, pass.Absent, pass.OutOfReach));
        Assert.Equal([there.Id], worklist.Written.Select(written => written.Id));
        Assert.Single(lines.Saying("holds nothing at all"));
    }

    [Fact(DisplayName = "a disk the driver sees and this process finds empty is a warning once, because what is wrong is this process's view of it")]
    public async Task ADiskTheDriverSeesAndThisProcessFindsEmptyIsAWarning()
    {
        using var disks = new TempTree();
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Spare, disks.Root));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(disks.Root);
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);

        CaptionPass pass = await Job(mounts: mounts).RunAsync(Cancel);

        Assert.Equal((0, 2), (pass.Read, pass.OutOfReach));
        Assert.Contains("holds nothing at all", Assert.Single(lines.At(LogLevel.Warning)).Text, StringComparison.Ordinal);
        Assert.Empty(worklist.Written);
    }

    [Fact(DisplayName = "a recording whose captions could not be taken is tried once a pass, however often the pass reads the queue again, and takes no other recording's place in it")]
    public async Task ARecordingThatFailsIsTriedOnceAPassHoweverOftenTheQueueIsRead()
    {
        using var disks = new TempTree();
        CaptionSubject failing = Recorded();
        worklist.Awaiting.Add(Subject(Spare));
        CaptionSubject behind = Recorded();
        transcriber.Answer = source => source.Contains(failing.FileName.Value, StringComparison.Ordinal)
            ? CaptionTranscription.Failed(CaptionFault.TimedOut, "it took too long")
            : CaptionTranscription.NothingShown();

        CaptionPass pass = await Job(
            Settings() with { AtMostAPass = 2 },
            mounts: WithTheSpareDiskAway(disks, FolderOfADiskAway.Missing)).RunAsync(Cancel);

        Assert.Equal((2, 1, 1, 1), (pass.Read, pass.Failed, pass.Absent, pass.OutOfReach));
        Assert.Equal([(failing.Id, CaptionState.Failed, (int?)null), (behind.Id, CaptionState.Absent, (int?)null)], worklist.Written);
    }

    [Fact(DisplayName = "a pass that gives way after it found a disk away counts as left for the next time only what waits on the disks that are there")]
    public async Task APassThatGivesWayCountsTheRecordingsOnADiskAwayApart()
    {
        using var disks = new TempTree();
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);
        Recorded();
        Recorded();
        transcriber.Answer = _ =>
        {
            watching.Anyone = true;

            return CaptionTranscription.NothingShown();
        };

        CaptionPass pass = await Job(mounts: WithTheSpareDiskAway(disks, FolderOfADiskAway.Missing)).RunAsync(Cancel);

        Assert.True(pass.Yielded);
        Assert.Equal((2, 1, 1, 2), (pass.Read, pass.Settled, pass.LeftForNextTime, pass.OutOfReach));
    }

    [Theory(DisplayName = "BR-PD-016: captions to be taken again for their text wait while their disk is away, one try a pass without a warning and without using up their tries, and those on the disks that are there are taken")]
    [InlineData(FolderOfADiskAway.Missing)]
    [InlineData(FolderOfADiskAway.Empty)]
    [InlineData(FolderOfADiskAway.HoldingAnotherDisksFiles)]
    public async Task CaptionsToBeTakenAgainWaitWhileTheirDiskIsAway(FolderOfADiskAway folder)
    {
        using var disks = new TempTree();
        CaptionSubject[] away = [Retakable(Spare), Retakable(Spare)];
        CaptionSubject there = Retakable();
        transcriber.Answer = _ => CaptionTranscription.Transcribed(
            new CaptionRecord(1440, 1080, TimeSpan.FromSeconds(2), Record(2).Cues, [new CaptionLine(0, "字")]));
        HeldOutputRootMounts mounts = WithTheSpareDiskAway(disks, folder);
        HandTurnedClock clock = new();
        CaptionJob job = Job(Settings() with { AtMostAPass = 2 }, mounts: mounts, clock: clock);

        CaptionPass first = await job.RunAsync(Cancel);

        Assert.Equal((1, 1, 1), (first.Read, first.Kept, first.Retaken));
        Assert.Equal([there.Id], worklist.Written.Select(written => written.Id));

        for (int pass = 0; pass < CaptionSettings.TriesAtMost; pass++)
        {
            clock.Turn(Settings().BetweenPasses);
            await job.RunAsync(Cancel);
        }

        Assert.Equal(1 + CaptionSettings.TriesAtMost, lines.Saying("is not within reach of this process").Count);
        Assert.Empty(lines.At(LogLevel.Warning));

        disks.Holding(Path.Combine("spare", away[0].FileName.Value), 16).Holding(Path.Combine("spare", away[1].FileName.Value), 16);
        clock.Turn(Settings().BetweenPasses);
        CaptionPass back = await job.RunAsync(Cancel);

        Assert.Equal((2, 2, 2), (back.Read, back.Kept, back.Retaken));
    }

    [Fact(DisplayName = "the captions of a recording on a disk the driver now names in another folder are taken from that folder")]
    public async Task TheCaptionsAreTakenFromTheFolderTheDriverNowNames()
    {
        string movedTo = Directory.CreateTempSubdirectory("carina-caption-moved-").FullName;

        try
        {
            File.WriteAllBytes(Path.Combine(recordings, "another-disks.ts"), new byte[16]);
            CaptionSubject subject = Subject();
            File.WriteAllBytes(Path.Combine(movedTo, subject.FileName.Value), new byte[16]);
            worklist.Awaiting.Add(subject);
            transcriber.Answer = _ => CaptionTranscription.Transcribed(Record(1));
            HeldOutputRootMounts mounts = new();
            mounts.Hold(new StorageRootPath(Bulk, recordings));
            mounts.SecondLook = _ => OutputRootSecondLook.Seen(movedTo);

            await Job(mounts: mounts).RunAsync(Cancel);

            Assert.Equal(Path.Combine(movedTo, subject.FileName.Value), Assert.Single(transcriber.Asked).Source);
            Assert.Equal([(subject.Id, CaptionState.Ready, (int?)1)], worklist.Written);
        }
        finally
        {
            Directory.Delete(movedTo, recursive: true);
        }
    }

    private CaptionSettings Settings() => new() { WrittenTo = shelved };

    private OutputRootMounts Both()
        => new(new IntegritySettings { OutputRoots = [new StorageRootPath(Bulk, recordings), new StorageRootPath(Elsewhere, recordings)] });

    private HeldOutputRootMounts WithTheSpareDiskAway(TempTree disks, FolderOfADiskAway folder)
    {
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, recordings), new StorageRootPath(Spare, FoldersOfDisksAway.Of(disks, "spare", folder)));
        mounts.SecondLook = _ => OutputRootSecondLook.Unseen;

        return mounts;
    }

    private CaptionJob Job(
        CaptionSettings? settings = null,
        string? mountedAt = null,
        IOutputRootMounts? mounts = null,
        TimeProvider? clock = null)
    {
        CaptionSettings chosen = settings ?? Settings();
        IOutputRootMounts known = mounts
            ?? new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Bulk, mountedAt ?? recordings)] });

        return new CaptionJob(
            Scopes(),
            transcriber,
            new CaptionShelf(chosen),
            chosen,
            known,
            new RecordingSources(known, new BoundedDiskReads(TimeProvider.System), clock ?? TimeProvider.System),
            turn,
            events,
            clock ?? TimeProvider.System,
            lines.For<CaptionJob>());
    }

    private IServiceScopeFactory Scopes()
    {
        ServiceCollection services = new();
        services.AddScoped<ICaptionWorklist>(_ => worklist);
        services.AddScoped<ICaptionRecords>(_ => new CaptionShelf(Settings()));
        services.AddScoped<CaptionRequeueDomainService>();
        services.AddScoped<IBusynessReader>(_ => new HeldBusyness(() => new Busyness(worklist.BeingRecorded, watching.Anyone, reservationStartsAt)));
        services.AddScoped<IArtefactCaptioning>(_ => captioning);

        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private CaptionSubject Recorded()
    {
        CaptionSubject subject = Subject();
        File.WriteAllBytes(Path.Combine(recordings, subject.FileName.Value), new byte[16]);
        worklist.Awaiting.Add(subject);

        return subject;
    }

    private CaptionSubject Retakable(OutputRoot? awayOn = null)
    {
        CaptionSubject subject = Subject(awayOn);

        if (awayOn is null)
        {
            File.WriteAllBytes(Path.Combine(recordings, subject.FileName.Value), new byte[16]);
        }

        new CaptionShelf(Settings()).KeepAsync(subject.Id, Record(1), Cancel).GetAwaiter().GetResult();
        worklist.Ready.Add(subject.Id);
        worklist.Retakable.Add(subject);

        return subject;
    }

    private static CaptionSubject Subject(OutputRoot? root = null)
    {
        RecordingId id = RecordingId.New();

        return new CaptionSubject(id, root ?? Bulk, RecordingFileName.For(id, ".ts"), Service);
    }

    private static CaptionRecord Record(int changes)
        => new(
            1440,
            1080,
            TimeSpan.FromSeconds(2),
            [.. Enumerable.Range(0, changes).Select(at => new CaptionCue(90_000L * at, new CaptionPlacement(0, 0, 1, 1, new byte[] { 1 })))]);

    private sealed class HeldCaptionWorklist : ICaptionWorklist
    {
        public List<CaptionSubject> Awaiting { get; } = [];

        public List<(RecordingId Id, CaptionState State, int? Pictures)> Written { get; } = [];

        public bool BeingRecorded { get; set; }

        public List<RecordingId> Ready { get; } = [];

        public List<CaptionSubject> Retakable { get; } = [];

        public HashSet<RecordingId> Gone { get; } = [];

        public int Reads { get; private set; }

        public int? AskedFor { get; private set; }

        public IReadOnlyList<OutputRoot> AskedWithin { get; private set; } = [];

        public bool HandsOverWhatIsOutOfReach { get; set; }

        public TaskCompletionSource? Gate { get; set; }

        public Exception? CannotBeWritten { get; set; }

        public async Task<IReadOnlyList<CaptionSubject>> AwaitingAsync(
            IReadOnlyList<OutputRoot> withinReach,
            int atMost,
            CancellationToken cancellationToken)
        {
            Reads++;
            AskedFor = atMost;
            AskedWithin = withinReach;

            if (Gate is { } waiting)
            {
                await waiting.Task.WaitAsync(cancellationToken);
            }

            return [.. Awaiting.Where(subject => HandsOverWhatIsOutOfReach || withinReach.Contains(subject.Root)).Take(atMost)];
        }

        public Task<int> WaitingOutOfReachAsync(IReadOnlyList<OutputRoot> withinReach, CancellationToken cancellationToken)
            => Task.FromResult(Awaiting.Count(subject => !withinReach.Contains(subject.Root)));

        public Task<IReadOnlyList<RecordingId>> ReadyAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<RecordingId>>([.. Ready]);

        public Task<IReadOnlyList<CaptionSubject>> ReadyAmongAsync(
            IReadOnlyCollection<RecordingId> among,
            IReadOnlyList<OutputRoot> withinReach,
            int atMost,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<CaptionSubject>>(
                [.. Retakable.Where(subject => among.Contains(subject.Id) && withinReach.Contains(subject.Root)).Take(atMost)]);

        public Task<bool> CaptionAsync(RecordingId id, CaptionState state, int? pictures, CancellationToken cancellationToken)
        {
            if (CannotBeWritten is { } unwritten)
            {
                return Task.FromException<bool>(unwritten);
            }

            if (Gone.Contains(id))
            {
                return Task.FromResult(false);
            }

            Written.Add((id, state, pictures));

            return Task.FromResult(true);
        }
    }

    private sealed class HeldTranscriber : ICaptionTranscriber
    {
        public Func<string, CaptionTranscription> Answer { get; set; } = _ => CaptionTranscription.NothingShown();

        public ConcurrentQueue<(string Source, ServiceId Service)> Asked { get; } = new();

        public Task<CaptionTranscription> TranscribeAsync(string source, ServiceId service, CancellationToken cancellationToken)
        {
            Asked.Enqueue((source, service));

            return Task.FromResult(Answer(source));
        }
    }

    private sealed class HeldArtefactCaptioning : IArtefactCaptioning
    {
        public int? AskedFor { get; private set; }

        public Func<CancellationToken, Task<bool>>? Busy { get; private set; }

        public Task<ArtefactCaptioningRound> CaptionAsync(
            int atMost,
            Func<CancellationToken, Task<bool>> busy,
            CancellationToken cancellationToken)
        {
            AskedFor = atMost;
            Busy = busy;

            return Task.FromResult(new ArtefactCaptioningRound(0, 0, 0, 0, false));
        }
    }

    private sealed class HeldWatching : IWatching
    {
        public bool Anyone { get; set; }
    }
}

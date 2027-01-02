using System.Text;

using Carina.Domain.Captions;
using Carina.Domain.Channels;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.DataBroadcast;

[Trait("Category", "Unit")]
public sealed class DataBroadcastJobTests : IDisposable
{
    private const int Entry = 0x40;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly OutputRoot Elsewhere = new("elsewhere");

    private static readonly OutputRoot Spare = new("spare");

    private static readonly ServiceId Service = new(1040);

    private static readonly DateTime Now = new(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly string recordings = Directory.CreateTempSubdirectory("carina-data-broadcast-recordings-").FullName;

    private readonly string shelved = Path.Combine(Directory.CreateTempSubdirectory("carina-data-broadcast-shelf-").FullName, "captions");

    private readonly HeldWorklist worklist = new();

    private readonly HeldTaker taker = new();

    private readonly HeldWatching watching = new();

    private readonly RecordingAppEvents events = new();

    private readonly RecordingReadTurn turn = new();

    private readonly WrittenLines lines = new();

    private readonly HeldBusyness busyness;

    private DateTime? reservationStartsAt;

    public DataBroadcastJobTests()
    {
        busyness = new HeldBusyness(() => new Busyness(worklist.BeingRecorded, watching.Anyone, reservationStartsAt));
    }

    public void Dispose()
    {
        turn.Dispose();
        Directory.Delete(recordings, recursive: true);
        Directory.Delete(Path.GetDirectoryName(shelved)!, recursive: true);
    }

    [Fact(DisplayName = "BR-BS-001: the record taken is kept on the shelf and the recording says it is made with how many modules")]
    public async Task TheRecordTakenIsKeptAndTheRecordingSaysItIsMade()
    {
        DataBroadcastSubject subject = Recorded();
        taker.Answer = _ => DataBroadcastTaking.Taken(Record("<bml>1</bml>", 2));

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, "Taken", 2)], worklist.Written);
        Assert.Equal(2, (await Shelf().ReadAsync(subject.Id, Cancel))!.Modules);
        Assert.Equal([(Path.Combine(recordings, subject.FileName.Value), Service)], taker.Asked);
        Assert.Equal((1, 1, 0, 0), (pass.Read, pass.Made, pass.Missing, pass.Failed));
        Assert.Equal(["recordings"], events.Signalled);
    }

    [Fact(DisplayName = "BR-BS-001: a recording with no data broadcast is missing, and a record kept before from its file goes")]
    public async Task ARecordingWithNoDataBroadcastIsMissing()
    {
        DataBroadcastSubject subject = Recorded();
        await Shelf().KeepAsync(subject.Id, Record("<bml>1</bml>"), Cancel);
        taker.Answer = _ => DataBroadcastTaking.Missing();

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, "Taken", 0)], worklist.Written);
        Assert.False(Shelf().Holds(subject.Id));
        Assert.Equal(1, pass.Missing);
    }

    [Theory(DisplayName = "BR-BS-001: a record that could not be taken, or whose taking threw, is a failure and nothing is kept")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordThatCouldNotBeTakenIsAFailure(bool throws)
    {
        DataBroadcastSubject subject = Recorded();
        taker.Answer = _ => throws
            ? throw new InvalidDataException("the disk went away")
            : DataBroadcastTaking.Failed(DataBroadcastFault.ClockUnread, "it exited 1");

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, "Failed", 0)], worklist.Written);
        Assert.False(Shelf().Holds(subject.Id));
        Assert.Equal(1, pass.Failed);
    }

    [Fact(DisplayName = "D-2: a recording whose file has gone keeps the record taken of it before, and is made with the modules it holds")]
    public async Task ARecordingWhoseFileHasGoneKeepsItsRecord()
    {
        DataBroadcastSubject subject = Recorded();
        await Shelf().KeepAsync(subject.Id, Record("<bml>1</bml>", 3), Cancel);
        File.Delete(Path.Combine(recordings, subject.FileName.Value));
        File.WriteAllBytes(Path.Combine(recordings, "another.m2ts"), new byte[16]);

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([(subject.Id, "Taken", 3)], worklist.Written);
        Assert.Equal("<bml>1</bml>", Body(await Shelf().ReadAsync(subject.Id, Cancel)));
        Assert.Empty(taker.Asked);
        Assert.Equal(1, pass.Made);
    }

    [Fact(DisplayName = "BR-BS-001: a recording whose file has gone and of which nothing was kept is missing, and nothing is read")]
    public async Task ARecordingWhoseFileHasGoneWithNothingKeptIsMissing()
    {
        File.WriteAllBytes(Path.Combine(recordings, "another.m2ts"), new byte[16]);
        DataBroadcastSubject gone = Subject();
        worklist.Awaiting.Add(gone);

        await Job().RunAsync(Cancel);

        Assert.Equal([(gone.Id, "Taken", 0)], worklist.Written);
        Assert.Empty(taker.Asked);
    }

    [Fact]
    public async Task AFileMissingFromARootThatHoldsNothingAtAllKeepsItsPlaceBecauseThatIsWhatALostMountLooksLike()
    {
        worklist.Awaiting.Add(Subject());

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal((0, 0, 1), (pass.Read, pass.Settled, pass.OutOfReach));
    }

    [Fact]
    public async Task ARecordingUnderARootThisProcessCannotFindKeepsItsPlace()
    {
        worklist.Awaiting.Add(Subject(Elsewhere));

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Equal(0, pass.Settled);
    }

    [Fact(DisplayName = "a recording handed over under a root nothing says where to find is not read, keeps its place and is one warning that names the root and the recording")]
    public async Task ARecordingHandedOverUnderARootNothingSaysWhereToFindKeepsItsPlace()
    {
        DataBroadcastSubject subject = Subject(Elsewhere);
        File.WriteAllBytes(Path.Combine(recordings, subject.FileName.Value), new byte[16]);
        worklist.Awaiting.Add(subject);
        worklist.HandsOverWhatIsOutOfReach = true;

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Empty(taker.Asked);
        Assert.Empty(worklist.Written);
        Assert.Equal((1, 0, 1), (pass.Read, pass.Settled, pass.LeftForNextTime));
        WrittenLine told = Assert.Single(lines.At(LogLevel.Warning));
        Assert.Equal((Elsewhere.Value, subject.Id.Wire), (told.Only("Root"), told.Only("Recording")));
        Assert.Contains("nothing tells this process where it is mounted", told.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a taking that throws is one error that carries what was thrown and names the recording, after the failure is written down")]
    public async Task ATakingThatThrowsIsOneErrorThatCarriesWhatWasThrown()
    {
        DataBroadcastSubject subject = Recorded();
        InvalidDataException thrown = new("the disk went away");
        taker.Answer = _ => throw thrown;

        await Job().RunAsync(Cancel);

        WrittenLine told = Assert.Single(lines.At(LogLevel.Error));
        Assert.Same(thrown, told.Thrown);
        Assert.Equal(subject.Id.Wire, told.Only("Recording"));
        Assert.StartsWith("Taking the data broadcast of recording", told.Text, StringComparison.Ordinal);
        Assert.Equal([(subject.Id, "Failed", 0)], worklist.Written);
    }

    [Fact(DisplayName = "a record taken without a carousel is kept, and each carousel left out is a warning that names the recording, the carousel and why")]
    public async Task ARecordTakenWithoutACarouselSaysWhichAndWhy()
    {
        DataBroadcastSubject subject = Recorded();
        taker.Answer = _ => DataBroadcastTaking.Taken(Record("<bml>1</bml>")) with
        {
            Dropped = [new DroppedCarousel(0x41, CarouselDropReason.TooManyModules), new DroppedCarousel(0x42, CarouselDropReason.TotalTooLarge)],
        };

        await Job().RunAsync(Cancel);

        IReadOnlyList<WrittenLine> told = lines.Saying("was taken without carousel");
        Assert.Equal([LogLevel.Warning, LogLevel.Warning], told.Select(line => line.Level));
        Assert.All(told, line => Assert.Equal(subject.Id.Wire, line.Only("Recording")));
        Assert.Equal(
            [(0x41, CarouselDropReason.TooManyModules), (0x42, CarouselDropReason.TotalTooLarge)],
            told.Select(line => ((int)line.Value("Tag")!, (CarouselDropReason)line.Value("Reason")!)));
        Assert.Equal([(subject.Id, "Taken", 1)], worklist.Written);
    }

    [Fact(DisplayName = "a root that holds nothing is a warning once however many recordings wait under it and however many passes go by, and one line says when it holds files again")]
    public async Task ARootThatHoldsNothingIsSaidOnceAndOnceMoreWhenItHoldsFilesAgain()
    {
        DataBroadcastSubject first = Subject();
        DataBroadcastSubject second = Subject();
        worklist.Awaiting.Add(first);
        worklist.Awaiting.Add(second);
        DataBroadcastJob job = Job();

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
        DataBroadcastSubject subject = Subject();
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
        DataBroadcastJob job = Job();

        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);
        await job.RunAsync(Cancel);

        Assert.Equal(
            [LogLevel.Information, LogLevel.Debug, LogLevel.Debug],
            lines.Starting("A data broadcast pass read").Select(line => line.Level));

        Recorded();
        await job.RunAsync(Cancel);

        WrittenLine settled = lines.Starting("A data broadcast pass read")[^1];
        Assert.Equal((LogLevel.Information, 2, 2), (settled.Level, (int)settled.Value("Read")!, (int)settled.Value("Missing")!));
    }

    [Fact(DisplayName = "a pass that gave way to somebody watching says so only at Debug")]
    public async Task APassThatGaveWaySaysSoOnlyAtDebug()
    {
        Recorded();
        Recorded();
        taker.Answer = _ =>
        {
            watching.Anyone = true;

            return DataBroadcastTaking.Missing();
        };

        await Job().RunAsync(Cancel);

        WrittenLine gaveWay = Assert.Single(lines.Starting("The data broadcast pass stopped"));
        Assert.Equal((LogLevel.Debug, 1), (gaveWay.Level, (int)gaveWay.Value("Left")!));
    }

    [Theory(DisplayName = "BR-BS-001: nothing is started while anything is being recorded or watched or a reservation starts within thirty minutes")]
    [InlineData("recording")]
    [InlineData("watching")]
    [InlineData("reservation")]
    public async Task NothingIsStartedWhileTheMachineIsBusy(string busy)
    {
        Recorded();
        worklist.FailedWithTriesLeft = 1;
        worklist.BeingRecorded = busy is "recording";
        watching.Anyone = busy is "watching";
        reservationStartsAt = busy is "reservation" ? Now.AddMinutes(30) : Now.AddMinutes(31);

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.True(pass.Yielded);
        Assert.Empty(taker.Asked);
        Assert.Empty(worklist.Written);
        Assert.Equal(1, worklist.FailedWithTriesLeft);
    }

    [Fact(DisplayName = "BR-BS-001: the machine is asked whether it is idle as of now, before anything is read")]
    public async Task TheMachineIsAskedWhetherItIsIdleAsOfNow()
    {
        await Job().RunAsync(Cancel);

        Assert.Equal([Now], busyness.Asked);
    }

    [Fact(DisplayName = "BR-BS-001: a pass stops before the next recording once somebody starts watching")]
    public async Task APassStopsBeforeTheNextRecordingOnceSomebodyStartsWatching()
    {
        Recorded();
        Recorded();
        taker.Answer = _ =>
        {
            watching.Anyone = true;

            return DataBroadcastTaking.Missing();
        };

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Single(taker.Asked);
        Assert.Equal((2, 1, 1, true), (pass.Read, pass.Settled, pass.LeftForNextTime, pass.Yielded));
    }

    [Fact(DisplayName = "BR-BS-001: records that failed with tries left, and records said to be made that are not kept or are kept empty, are put back to be taken again")]
    public async Task FailedAndLostRecordsArePutBack()
    {
        RecordingId kept = RecordingId.New();
        RecordingId lost = RecordingId.New();
        RecordingId broken = RecordingId.New();
        await Shelf().KeepAsync(kept, Record("<bml>1</bml>"), Cancel);
        await File.WriteAllBytesAsync(Shelf().PathOf(broken)!, [], Cancel);
        worklist.Made.AddRange([kept, lost, broken]);
        worklist.FailedWithTriesLeft = 2;

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Equal([lost, broken], worklist.Lost);
        Assert.Equal(0, worklist.FailedWithTriesLeft);
        Assert.Equal(4, pass.Requeued);
        Assert.Equal(["recordings"], events.Signalled);
    }

    [Fact(DisplayName = "BR-BS-001: recordings that ended with no record due are put to coming first, even when the machine is busy")]
    public async Task RecordingsThatEndedWithNoRecordDueArePutToComingFirst()
    {
        worklist.EndedNotYetDue = 2;
        watching.Anyone = true;

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.Equal(0, worklist.EndedNotYetDue);
        Assert.Equal((true, 2), (pass.Yielded, pass.Requeued));
        Assert.Equal(["recordings"], events.Signalled);
    }

    [Fact(DisplayName = "BR-BS-001: a recording that goes while its data broadcast is taken keeps nothing on the shelf")]
    public async Task ARecordingThatGoesKeepsNothing()
    {
        DataBroadcastSubject subject = Recorded();
        worklist.Gone.Add(subject.Id);
        taker.Answer = _ => DataBroadcastTaking.Taken(Record("<bml>1</bml>"));

        DataBroadcastPass pass = await Job().RunAsync(Cancel);

        Assert.False(Shelf().Holds(subject.Id));
        Assert.Equal(0, pass.Settled);
    }

    [Fact(DisplayName = "BR-BS-001: a recording is read in the turn shared with the captions, and waits while the captions hold it")]
    public async Task ARecordingIsReadInTheTurnSharedWithTheCaptions()
    {
        Recorded();
        bool heldMeanwhile = false;
        taker.Answer = _ =>
        {
            heldMeanwhile = turn.Held;

            return DataBroadcastTaking.Missing();
        };
        IDisposable captions = await turn.TakeAsync(Cancel);

        Task<DataBroadcastPass> pass = Job().RunAsync(Cancel);
        bool askedWhileCaptionsRead = !taker.Asked.IsEmpty;
        captions.Dispose();
        await pass;

        Assert.False(askedWhileCaptionsRead);
        Assert.True(heldMeanwhile);
        Assert.Single(taker.Asked);
        Assert.False(turn.Held);
    }

    [Fact(DisplayName = "BR-BS-001: somebody who starts watching while the pass waits for its turn stops it before anything is read, and the turn is given back")]
    public async Task SomebodyWhoStartsWatchingWhileThePassWaitsForItsTurnStopsIt()
    {
        DataBroadcastSubject subject = Recorded();
        IDisposable captions = await turn.TakeAsync(Cancel);

        Task<DataBroadcastPass> waiting = Job().RunAsync(Cancel);
        watching.Anyone = true;
        captions.Dispose();
        DataBroadcastPass pass = await waiting;

        Assert.True(pass.Yielded);
        Assert.Empty(taker.Asked);
        Assert.DoesNotContain(worklist.Written, written => written.Id == subject.Id);
        Assert.False(turn.Held);
    }

    [Fact]
    public async Task APassWithNowhereToKeepRecordsRefusesAndReadsNothing()
    {
        Recorded();

        DataBroadcastPass pass = await Job(new CaptionSettings()).RunAsync(Cancel);

        Assert.True(pass.NowhereToKeepThem);
        Assert.Empty(taker.Asked);
    }

    [Fact]
    public async Task APassAskedForWhileOneIsRunningIsRefused()
    {
        Recorded();
        DataBroadcastJob job = Job();
        TaskCompletionSource release = new();
        taker.Gate = release.Task;

        Task<DataBroadcastPass> first = job.RunAsync(Cancel);
        DataBroadcastPass second = await job.RunAsync(Cancel);
        release.SetResult();
        await first;

        Assert.True(second.AlreadyRunning);
    }

    [Fact(DisplayName = "BR-BS-001: the newest recordings are asked for, as many as a pass takes, under the roots within reach")]
    public async Task TheNewestRecordingsAreAskedForUnderTheRootsWithinReach()
    {
        await Job(new CaptionSettings { WrittenTo = shelved, AtMostAPass = 2 }).RunAsync(Cancel);

        Assert.Equal(2, worklist.AskedFor);
        Assert.Equal([Bulk], worklist.AskedWithin);
    }

    [Fact(DisplayName = "a root that held nothing and then cannot be read is a warning anew that carries what went wrong, and only Debug while that lasts")]
    public async Task ARootLostForAnotherReasonThanBeforeIsAWarningAnew()
    {
        string mount = Directory.CreateDirectory(Path.Combine(recordings, "mount")).FullName;
        worklist.Awaiting.Add(Subject());
        DataBroadcastJob job = Job(mountedAt: mount);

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

    [Fact(DisplayName = "a taking that throws is still one error that carries what was thrown and names the recording when writing the failure down throws as well")]
    public async Task ATakingThatThrowsIsStillSaidWhenWritingTheFailureDownThrows()
    {
        DataBroadcastSubject subject = Recorded();
        InvalidDataException thrown = new("the disk went away");
        TimeoutException unwritten = new("the ledger did not answer");
        taker.Answer = _ => throw thrown;
        worklist.CannotBeWritten = unwritten;

        TimeoutException surfaced = await Assert.ThrowsAsync<TimeoutException>(() => Job().RunAsync(Cancel));

        Assert.Same(unwritten, surfaced);
        WrittenLine told = Assert.Single(lines.At(LogLevel.Error));
        Assert.Same(thrown, told.Thrown);
        Assert.Equal(subject.Id.Wire, told.Only("Recording"));
        Assert.StartsWith("Taking the data broadcast of recording", told.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a recording missing from a found disk the driver does not name or does not answer for keeps its place, though another disk's files sit in the folder last held for it, and nothing is written about it")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordingMissingFromADiskTheDriverDoesNotVouchForKeepsItsPlace(bool answered)
    {
        File.WriteAllBytes(Path.Combine(recordings, "another-disks.m2ts"), new byte[16]);
        worklist.Awaiting.Add(Subject());
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, recordings));
        mounts.SecondLook = _ => answered ? OutputRootSecondLook.Unseen : OutputRootSecondLook.Unanswered;

        await Job(mounts: mounts).RunAsync(Cancel);
        await Job(mounts: mounts).RunAsync(Cancel);

        Assert.Empty(worklist.Written);
        Assert.Empty(taker.Asked);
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
        DataBroadcastJob job = Job(mounts: mounts, clock: clock);

        DataBroadcastPass first = await job.RunAsync(Cancel);
        int triedAtFirst = lines.Saying("is not within reach of this process").Count;
        clock.Turn(Settings().BetweenPasses);
        DataBroadcastPass scheduled = await job.RunAsync(Cancel);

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
        Assert.Empty(taker.Asked);
    }

    [Theory(DisplayName = "a pass whose newest waiting recordings are all on a disk that is away still takes the data broadcast of those on the disks that are there, as many as one pass takes")]
    [InlineData(FolderOfADiskAway.Missing)]
    [InlineData(FolderOfADiskAway.Empty)]
    [InlineData(FolderOfADiskAway.HoldingAnotherDisksFiles)]
    public async Task APassStillReadsTheDisksThatAreThereWhenTheNewestWaitOnADiskAway(FolderOfADiskAway folder)
    {
        using var disks = new TempTree();
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);
        DataBroadcastSubject[] there = [Recorded(), Recorded(), Recorded()];

        DataBroadcastPass pass = await Job(Settings() with { AtMostAPass = 2 }, mounts: WithTheSpareDiskAway(disks, folder)).RunAsync(Cancel);

        Assert.Equal((2, 2, 2, 0), (pass.Read, pass.Missing, pass.OutOfReach, pass.LeftForNextTime));
        Assert.Equal([there[0].Id, there[1].Id], worklist.Written.Select(written => written.Id));
        Assert.Equal(2, taker.Asked.Count);
    }

    [Fact(DisplayName = "a configured root whose mount has gone takes one try of a pass and leaves the rest of the pass to the roots that are there")]
    public async Task AConfiguredRootWhoseMountHasGoneTakesOneTryOfAPass()
    {
        using var disks = new TempTree();
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, recordings), new StorageRootPath(Spare, disks.Root));
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);
        DataBroadcastSubject there = Recorded();

        DataBroadcastPass pass = await Job(Settings() with { AtMostAPass = 2 }, mounts: mounts).RunAsync(Cancel);

        Assert.Equal((1, 1, 2), (pass.Read, pass.Missing, pass.OutOfReach));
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

        DataBroadcastPass pass = await Job(mounts: mounts).RunAsync(Cancel);

        Assert.Equal((0, 2), (pass.Read, pass.OutOfReach));
        Assert.Contains("holds nothing at all", Assert.Single(lines.At(LogLevel.Warning)).Text, StringComparison.Ordinal);
        Assert.Empty(worklist.Written);
    }

    [Fact(DisplayName = "a pass that gives way after it found a disk away counts as left for the next time only what waits on the disks that are there")]
    public async Task APassThatGivesWayCountsTheRecordingsOnADiskAwayApart()
    {
        using var disks = new TempTree();
        worklist.Awaiting.AddRange([Subject(Spare), Subject(Spare)]);
        Recorded();
        Recorded();
        taker.Answer = _ =>
        {
            watching.Anyone = true;

            return DataBroadcastTaking.Missing();
        };

        DataBroadcastPass pass = await Job(mounts: WithTheSpareDiskAway(disks, FolderOfADiskAway.Missing)).RunAsync(Cancel);

        Assert.True(pass.Yielded);
        Assert.Equal((2, 1, 1, 2), (pass.Read, pass.Settled, pass.LeftForNextTime, pass.OutOfReach));
    }

    [Fact(DisplayName = "the data broadcast of a recording on a disk the driver now names in another folder is taken from that folder")]
    public async Task TheDataBroadcastIsTakenFromTheFolderTheDriverNowNames()
    {
        string movedTo = Directory.CreateTempSubdirectory("carina-data-broadcast-moved-").FullName;

        try
        {
            File.WriteAllBytes(Path.Combine(recordings, "another-disks.m2ts"), new byte[16]);
            DataBroadcastSubject subject = Subject();
            File.WriteAllBytes(Path.Combine(movedTo, subject.FileName.Value), new byte[16]);
            worklist.Awaiting.Add(subject);
            HeldOutputRootMounts mounts = new();
            mounts.Hold(new StorageRootPath(Bulk, recordings));
            mounts.SecondLook = _ => OutputRootSecondLook.Seen(movedTo);

            await Job(mounts: mounts).RunAsync(Cancel);

            Assert.Equal(Path.Combine(movedTo, subject.FileName.Value), Assert.Single(taker.Asked).Source);
        }
        finally
        {
            Directory.Delete(movedTo, recursive: true);
        }
    }

    private CaptionSettings Settings() => new() { WrittenTo = shelved };

    private DataBroadcastShelf Shelf() => new(Settings(), NullLogger<DataBroadcastShelf>.Instance);

    private HeldOutputRootMounts WithTheSpareDiskAway(TempTree disks, FolderOfADiskAway folder)
    {
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Bulk, recordings), new StorageRootPath(Spare, FoldersOfDisksAway.Of(disks, "spare", folder)));
        mounts.SecondLook = _ => OutputRootSecondLook.Unseen;

        return mounts;
    }

    private DataBroadcastJob Job(
        CaptionSettings? settings = null,
        string? mountedAt = null,
        IOutputRootMounts? mounts = null,
        TimeProvider? clock = null)
    {
        CaptionSettings chosen = settings ?? Settings();
        IOutputRootMounts known = mounts
            ?? new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Bulk, mountedAt ?? recordings)] });

        return new DataBroadcastJob(
            Scopes(chosen),
            taker,
            new DataBroadcastShelf(chosen, NullLogger<DataBroadcastShelf>.Instance),
            chosen,
            known,
            new RecordingSources(known, new BoundedDiskReads(TimeProvider.System), clock ?? new HeldClock(Now)),
            turn,
            events,
            clock ?? new HeldClock(Now),
            lines.For<DataBroadcastJob>());
    }

    private IServiceScopeFactory Scopes(CaptionSettings settings)
    {
        ServiceCollection services = new();
        services.AddScoped<IDataBroadcastWorklist>(_ => worklist);
        services.AddScoped<IBusynessReader>(_ => busyness);
        services.AddSingleton<IDataBroadcastRecords>(new DataBroadcastShelf(settings, NullLogger<DataBroadcastShelf>.Instance));
        services.AddScoped<DataBroadcastRequeueDomainService>();

        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private DataBroadcastSubject Recorded()
    {
        DataBroadcastSubject subject = Subject();
        File.WriteAllBytes(Path.Combine(recordings, subject.FileName.Value), new byte[16]);
        worklist.Awaiting.Add(subject);

        return subject;
    }

    private static DataBroadcastSubject Subject(OutputRoot? root = null)
    {
        RecordingId id = RecordingId.New();

        return new DataBroadcastSubject(id, root ?? Bulk, RecordingFileName.For(id, ".m2ts"), Service);
    }

    private static DataBroadcastRecord Record(string startup, int modules = 1)
        => new(
            0,
            Entry,
            [
                new RecordedCarousel(
                    Entry,
                    1,
                    [
                        .. Enumerable.Range(0, modules).Select(module => new ModuleVersion(
                            Entry,
                            module,
                            1,
                            0,
                            0,
                            [new CarouselResource("startup.bml", "text/X-arib-bml", ResourceForm.Text, Encoding.UTF8.GetBytes(startup))])),
                    ]),
            ],
            [],
            false);

    private static string Body(DataBroadcastRecord? record)
        => Encoding.UTF8.GetString(record!.Carousels[0].Versions[0].Resources[0].Body.Span);

    private sealed class HeldClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }

    private sealed class HeldWatching : IWatching
    {
        public bool Anyone { get; set; }
    }

    private sealed class HeldTaker : IDataBroadcastTaker
    {
        public Func<string, DataBroadcastTaking> Answer { get; set; } = _ => DataBroadcastTaking.Missing();

        public System.Collections.Concurrent.ConcurrentQueue<(string Source, ServiceId Service)> Asked { get; } = new();

        public Task? Gate { get; set; }

        public async Task<DataBroadcastTaking> TakeAsync(string source, ServiceId service, CancellationToken cancellationToken)
        {
            Asked.Enqueue((source, service));

            if (Gate is { } gate)
            {
                await gate;
            }

            return Answer(source);
        }
    }

    private sealed class HeldWorklist : IDataBroadcastWorklist
    {
        public List<DataBroadcastSubject> Awaiting { get; } = [];

        public List<(RecordingId Id, string Move, int Modules)> Written { get; } = [];

        public List<RecordingId> Made { get; } = [];

        public List<RecordingId> Lost { get; } = [];

        public HashSet<RecordingId> Gone { get; } = [];

        public bool BeingRecorded { get; set; }

        public Exception? CannotBeWritten { get; set; }

        public int FailedWithTriesLeft { get; set; }

        public int EndedNotYetDue { get; set; }

        public int? AskedFor { get; private set; }

        public IReadOnlyList<OutputRoot> AskedWithin { get; private set; } = [];

        public bool HandsOverWhatIsOutOfReach { get; set; }

        public Task<IReadOnlyList<DataBroadcastSubject>> AwaitingAsync(
            IReadOnlyList<OutputRoot> withinReach,
            int atMost,
            CancellationToken cancellationToken)
        {
            AskedFor = atMost;
            AskedWithin = withinReach;

            return Task.FromResult<IReadOnlyList<DataBroadcastSubject>>(
                [.. Awaiting.Where(subject => (HandsOverWhatIsOutOfReach || withinReach.Contains(subject.Root)) && Written.All(written => written.Id != subject.Id)).Take(atMost)]);
        }

        public Task<int> WaitingOutOfReachAsync(IReadOnlyList<OutputRoot> withinReach, CancellationToken cancellationToken)
            => Task.FromResult(Awaiting.Count(subject => !withinReach.Contains(subject.Root)));

        public Task<IReadOnlyList<RecordingId>> MadeAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<RecordingId>>([.. Made]);

        public Task<int> CatchUpEndedAsync(CancellationToken cancellationToken)
        {
            int caughtUp = EndedNotYetDue;
            EndedNotYetDue = 0;

            return Task.FromResult(caughtUp);
        }

        public Task<int> RetryFailedAsync(CancellationToken cancellationToken)
        {
            int retried = FailedWithTriesLeft;
            FailedWithTriesLeft = 0;

            return Task.FromResult(retried);
        }

        public Task<bool> LostAsync(RecordingId id, CancellationToken cancellationToken)
        {
            Lost.Add(id);

            return Task.FromResult(true);
        }

        public Task<bool> TakenAsync(RecordingId id, int modules, CancellationToken cancellationToken)
            => Write(id, "Taken", modules);

        public Task<bool> FailedAsync(RecordingId id, CancellationToken cancellationToken)
            => Write(id, "Failed", 0);

        private Task<bool> Write(RecordingId id, string move, int modules)
        {
            if (CannotBeWritten is { } unwritten)
            {
                return Task.FromException<bool>(unwritten);
            }

            if (Gone.Contains(id))
            {
                return Task.FromResult(false);
            }

            Written.Add((id, move, modules));

            return Task.FromResult(true);
        }
    }
}

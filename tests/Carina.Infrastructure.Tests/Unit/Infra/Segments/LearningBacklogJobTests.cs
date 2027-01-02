using Carina.Domain.Captions;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using static Carina.Infrastructure.Tests.Unit.Infra.Segments.LearningFollowHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class LearningBacklogJobTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly LearningBacklogHarness harness = new();

    public static TheoryData<string> Occupied => ["recording", "watching", "a reservation soon"];

    public void Dispose() => harness.Dispose();

    [Fact(DisplayName = "in spare time the most recently started recording waiting is read from the head of its file to the end, its record reading")]
    public async Task InSpareTimeTheNewestRecordingWaitingIsRead()
    {
        harness.Ended(90, 7601);
        Recording newest = harness.Ended(40, 7602);
        harness.Programmes.Guides(newest, Now.AddMinutes(25));
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);

        LearningExtraction record = Assert.IsType<LearningExtraction>(harness.Records.Row(newest.Id));
        Assert.Equal((LearningExtractionState.Reading, ExtractionVersion.Current), (record.State, record.Version));
        Assert.Equal(ProgrammeCopy.Of(newest, Now.AddMinutes(25)), record.Programme);
        Assert.Equal((SpareTimeVerdict.Spare, newest.Id, newest.Id), (look.Verdict, look.Began, look.Reading));
        await Eventually.Happens(() => !harness.Reader.Asked.IsEmpty, "the reading never began");
        FollowedRecording read = Assert.Single(harness.Reader.Asked);
        Assert.Equal((newest.Id, harness.Source(newest), newest.ServiceId), (read.Id, read.Source, read.Service));
        Assert.Equal((LearningExtractionState.Reading, true), (read.Held, read.HasEnded));
    }

    [Fact(DisplayName = "only one recording is read at a time, and the next begins once the one before has settled")]
    public async Task OnlyOneRecordingIsReadAtATime()
    {
        Recording older = harness.Ended(90, 7603);
        Recording newer = harness.Ended(40, 7604);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);

        LearningBacklogLook meanwhile = await job.LookAsync(Cancel);

        Assert.Equal((null, newer.Id), (meanwhile.Began, meanwhile.Reading));
        Assert.Null(harness.Records.Row(older.Id));

        harness.Reader.Release(newer.Id);
        await LetGoAsync(job, newer);

        Assert.Equal(LearningExtractionState.Done, harness.Records.Row(newer.Id)?.State);
        Assert.Equal(older.Id, job.Reading);
        Assert.Equal(LearningExtractionState.Reading, harness.Records.Row(older.Id)?.State);
        Assert.Single(harness.Records.All(), record => record.State is LearningExtractionState.Reading);
    }

    [Fact(DisplayName = "a recording is not read while another is recorded as being read, and nothing is read twice at once")]
    public async Task ARecordingIsNotReadWhileAnotherIs()
    {
        Recording elsewhere = harness.Ended(120, 7605);
        harness.Records.Hold(Left(elsewhere, LearningExtractionState.Done));
        Recording waiting = harness.Ended(30, 7606);
        harness.Records.MovesBeforeSaving = id =>
        {
            if (id.Equals(waiting.Id) && harness.Records.Row(elsewhere.Id)?.State is LearningExtractionState.Done)
            {
                harness.Records.Hold(Left(elsewhere, LearningExtractionState.Reading));
            }

            return false;
        };
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);

        Assert.Null(look.Began);
        Assert.Null(job.Reading);
        Assert.Equal(LearningExtractionState.Waiting, harness.Records.Row(waiting.Id)?.State);
        Assert.Single(harness.Records.All(), record => record.State is LearningExtractionState.Reading);
        Assert.Empty(harness.Reader.Asked);
    }

    [Fact(DisplayName = "a record left reading while nothing is read is put back to wait at the next look, and its recording read again")]
    public async Task ARecordLeftReadingWhileNothingIsReadIsPutBack()
    {
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);
        Recording left = harness.Ended(30, 7628);
        harness.Records.Hold(Left(left, LearningExtractionState.Reading));

        LearningBacklogLook look = await job.LookAsync(Cancel);

        Assert.Equal((1, left.Id), (look.Recovered, look.Began));
        Assert.Equal(LearningExtractionState.Reading, harness.Records.Row(left.Id)?.State);
        Assert.Empty(harness.Records.Row(left.Id)!.Gaps);
    }

    [Fact(DisplayName = "a reading that ended leaving its record reading is held until its record is taken as failed, though the first write fails")]
    public async Task AReadingLeftUnsettledIsHeldUntilItsRecordIsWritten()
    {
        harness.Reader.LeavesItsRecord = true;
        Recording recording = harness.Ended(40, 7634);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);
        await Eventually.Happens(() => harness.Records.Row(recording.Id)?.ReadThrough == HeldReader.ReadsAtOnce, "the reading never read");
        harness.Records.FailsSaving = _ => true;
        harness.Reader.Release(recording.Id);

        await Eventually.Yields(
            async () => await RefusedAsync(job),
            refused => refused,
            _ => "the look wrote nothing",
            "the ended reading was never settled");

        Assert.Equal(recording.Id, job.Reading);
        Assert.Equal(LearningExtractionState.Reading, harness.Records.Row(recording.Id)?.State);

        harness.Records.FailsSaving = null;
        harness.Watching.Anyone = true;
        await job.LookAsync(Cancel);

        Assert.Null(job.Reading);
        Assert.Equal(
            (LearningExtractionState.Failed, LearningBacklogJob.LeftUnsettled),
            (harness.Records.Row(recording.Id)?.State, harness.Records.Row(recording.Id)?.Failure?.Reason));
    }

    [Theory(DisplayName = "outside spare time nothing begins: while recording, while watching, or with a reservation within thirty minutes")]
    [MemberData(nameof(Occupied))]
    public async Task OutsideSpareTimeNothingBegins(string occupied)
    {
        Recording ended = harness.Ended(40, 7607);
        SpareTimeVerdict expected = await OccupyAsync(occupied);

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(expected, look.Verdict);
        Assert.Null(look.Began);
        Assert.Null(harness.Records.Row(ended.Id));
        Assert.Empty(harness.Reader.Asked);
    }

    [Fact(DisplayName = "a reservation further away than thirty minutes, its margin counted, leaves spare time")]
    public async Task AReservationFurtherAwayLeavesSpareTime()
    {
        Recording ended = harness.Ended(40, 7608);
        await harness.Reservations.AddAsync(ReservationFixtures.Planned(startAt: Now.AddMinutes(45), marginBefore: Margin.OfSeconds(10 * 60)), Cancel);
        await harness.Reservations.AddAsync(ReservationFixtures.Planned(startAt: Now.AddHours(-3), endAt: Now.AddHours(-2)), Cancel);

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(ended.Id, look.Began);
    }

    [Fact(DisplayName = "a recording begun is read to its end though recording starts meanwhile, and the next waits for spare time again")]
    public async Task ARecordingBegunIsReadToItsEndThoughRecordingStarts()
    {
        Recording older = harness.Ended(90, 7609);
        Recording newer = harness.Ended(40, 7610);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);
        harness.BeingRecorded(7611);
        harness.Watching.Anyone = true;

        LearningBacklogLook meanwhile = await job.LookAsync(Cancel);

        Assert.Equal(newer.Id, meanwhile.Reading);
        Assert.Empty(harness.Reader.Stopped);

        harness.Reader.Release(newer.Id);
        LearningBacklogLook after = await LetGoAsync(job, newer);

        Assert.Equal(LearningExtractionState.Done, harness.Records.Row(newer.Id)?.State);
        Assert.Equal((SpareTimeVerdict.Recording, null), (after.Verdict, after.Began));
        Assert.Null(harness.Records.Row(older.Id));
    }

    [Fact(DisplayName = "a recording whose row goes while it is read is read no further, and its record keeps what was read, partway")]
    public async Task ARecordingWhoseRowGoesEndsPartway()
    {
        Recording recording = harness.Ended(40, 7613);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);
        await Eventually.Happens(() => harness.Records.Row(recording.Id)?.ReadThrough == HeldReader.ReadsAtOnce, "the reading never read");

        harness.Worklist.Recordings.Remove(recording);
        await job.LookAsync(Cancel);

        await Eventually.Happens(() => harness.Records.Row(recording.Id)?.State is LearningExtractionState.Partial, "the reading never stopped partway");
        Assert.Equal(HeldReader.ReadsAtOnce, harness.Records.Row(recording.Id)?.ReadThrough);
        Assert.True(Assert.Single(harness.Reader.Asked).HasGone);
    }

    [Fact(DisplayName = "a recording whose file goes while it is read is read no further, and its record keeps what was read, partway")]
    public async Task ARecordingWhoseFileGoesEndsPartway()
    {
        Recording recording = harness.Ended(40, 7614);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);
        await Eventually.Happens(() => !harness.Reader.Asked.IsEmpty, "the reading never began");

        File.Delete(harness.Source(recording));
        await job.LookAsync(Cancel);

        await Eventually.Happens(() => harness.Records.Row(recording.Id)?.State is LearningExtractionState.Partial, "the reading never stopped partway");
    }

    [Fact(DisplayName = "the recording's file is still there, as it was, once it has been read")]
    public async Task TheFileIsStillThereOnceRead()
    {
        Recording recording = harness.Ended(40, 7615);
        byte[] before = await File.ReadAllBytesAsync(harness.Source(recording));
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);

        harness.Reader.Release(recording.Id);
        await LetGoAsync(job, recording);

        Assert.Equal(LearningExtractionState.Done, harness.Records.Row(recording.Id)?.State);
        Assert.Equal(before, await File.ReadAllBytesAsync(harness.Source(recording)));
    }

    [Fact(DisplayName = "a recording whose file is out of reach is passed over and keeps waiting, and the next is read")]
    public async Task ARecordingOutOfReachIsPassedOver()
    {
        Recording reachable = harness.Ended(90, 7616);
        Recording withoutAFile = harness.Ended(40, 7617, withAFile: false);
        Recording waitingWithoutAFile = harness.Ended(30, 7618, withAFile: false);
        harness.Records.Hold(LearningExtraction.Waiting(waitingWithoutAFile.Id, ProgrammeCopy.Of(waitingWithoutAFile, null), Now));
        Recording unmounted = harness.Ended(20, 7619, root: Unmounted);

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((reachable.Id, 2), (look.Began, look.OutOfReach));
        Assert.Null(harness.Records.Row(withoutAFile.Id));
        Assert.Equal(LearningExtractionState.Waiting, harness.Records.Row(waitingWithoutAFile.Id)?.State);
        Assert.Null(harness.Records.Row(unmounted.Id));
    }

    [Fact(DisplayName = "a recording handed over under a root this process does not mount is counted out of reach and keeps waiting, though a file of its name is there")]
    public async Task ARecordingHandedOverUnderARootNotMountedIsPassedOver()
    {
        harness.Worklist.HandsOverWhatIsOutOfReach = true;
        Recording unmounted = harness.Ended(20, 7640, root: Unmounted);

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((null, 1), (look.Began, look.OutOfReach));
        Assert.Null(harness.Records.Row(unmounted.Id));
    }

    [Fact(DisplayName = "more recordings out of reach than a look takes at once are passed over, and an older one whose file is there is read")]
    public async Task MoreRecordingsOutOfReachThanALookTakesArePassedOver()
    {
        Recording older = harness.Ended(600, 7630);

        for (int unreachable = 0; unreachable <= LearningBacklogSettings.Default.AtMostALook; unreachable++)
        {
            harness.Ended(500 - unreachable, 7700 + unreachable, withAFile: false);
        }

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((older.Id, LearningBacklogSettings.Default.AtMostALook + 1), (look.Began, look.OutOfReach));
    }

    [Fact(DisplayName = "a recording that failed is not read, its file or no")]
    public async Task ARecordingThatFailedIsNotRead()
    {
        Recording failed = harness.Ended(40, 7631, failed: true);

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((null, 0), (look.Began, look.OutOfReach));
        Assert.Null(harness.Records.Row(failed.Id));
    }

    [Fact(DisplayName = "a record done or partway before them is given whether captions are shown, though more whose captions are not kept than a look takes come first")]
    public async Task CaptionsNotKeptDoNotHoldBackTheRest()
    {
        Recording older = harness.Ended(600, 7632);
        older.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(older, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[older.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)]);

        for (int lost = 0; lost <= LearningBacklogSettings.Default.AtMostALook; lost++)
        {
            Recording newer = harness.Ended(500 - lost, 7800 + lost);
            newer.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
            harness.Records.Hold(Read(newer, TimeSpan.FromSeconds(60)));
        }

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(1, look.Captioned);
        Assert.Contains(harness.Data.Of(older.Id), block => block.Kind is LearningDataKind.CaptionPresence);
    }

    [Fact(DisplayName = "a record waiting, failed with a try left, done another way or left partway before the end is read again from the head")]
    public async Task ARecordThatWaitsIsReadAgain()
    {
        Recording partway = harness.Ended(40, 7620);
        harness.Records.Hold(LeftPartwayBeforeTheEnd(partway));
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);
        await Eventually.Happens(() => harness.Reader.Found.ContainsKey(partway.Id), "the reading never began");

        Assert.Equal(partway.Id, look.Began);
        Assert.Equal((LearningExtractionState.Reading, TimeSpan.Zero, 0), harness.Reader.Found[partway.Id]);
    }

    [Fact(DisplayName = "a record done the way it is done now, or out of tries, is not read again")]
    public async Task ARecordThatDoesNotWaitIsNotReadAgain()
    {
        Recording done = harness.Ended(40, 7621);
        harness.Records.Hold(Left(done, LearningExtractionState.Done));
        Recording spent = harness.Ended(30, 7622);
        harness.Records.Hold(Spent(spent));

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Null(look.Began);
        Assert.Equal(LearningExtractionState.Done, harness.Records.Row(done.Id)?.State);
        Assert.Equal(LearningExtractionState.Failed, harness.Records.Row(spent.Id)?.State);
    }

    [Fact(DisplayName = "at the first look a record left reading waits to be read, whether or not it is spare time")]
    public async Task AtTheFirstLookARecordLeftReadingWaits()
    {
        Recording recording = harness.Ended(40, 7623);
        harness.Records.Hold(Left(recording, LearningExtractionState.Reading));
        harness.Watching.Anyone = true;

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((1, SpareTimeVerdict.Watching), (look.Recovered, look.Verdict));
        Assert.Equal(LearningExtractionState.Waiting, harness.Records.Row(recording.Id)?.State);
    }

    [Fact(DisplayName = "a reading that ends leaving its record reading is taken as failed, so that it is tried again a few times only")]
    public async Task AReadingThatLeavesItsRecordReadingIsTakenAsFailed()
    {
        harness.Reader.LeavesItsRecord = true;
        Recording recording = harness.Ended(40, 7624);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);

        harness.Reader.Release(recording.Id);
        LearningExtraction? record = await Eventually.Yields(
            async () =>
            {
                await job.LookAsync(Cancel);

                return harness.Records.Row(recording.Id);
            },
            found => found is { State: LearningExtractionState.Failed, CanRetry: false },
            found => $"{found?.State} after {found?.Failures} failure(s)",
            "the reading was never given up");

        Assert.Equal(LearningExtraction.MostRetries + 1, record?.Failures);
        Assert.Equal(LearningBacklogJob.LeftUnsettled, record?.Failure?.Reason);
        Assert.Equal(LearningExtraction.MostRetries + 1, harness.Reader.Asked.Count);
    }

    [Fact(DisplayName = "in spare time a recording read whose captions are ready is given whether captions are shown, second by second, chunk by chunk")]
    public async Task ARecordingWhoseCaptionsAreReadyIsGivenWhetherCaptionsAreShown()
    {
        Recording captioned = harness.Ended(40, 7625);
        captioned.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(captioned, TimeSpan.FromSeconds(1300)));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.FromSeconds(10), [Cue(15.5, shown: true), Cue(17, shown: false)]);
        Recording without = harness.Ended(30, 7626);
        without.Caption(CaptionState.Absent, null, Now.AddMinutes(-20));
        harness.Records.Hold(Read(without, TimeSpan.FromSeconds(1300)));

        LearningBacklogJob job = harness.Job();
        LearningBacklogLook look = await job.LookAsync(Cancel);

        LearningDataBlock[] shown = [.. harness.Data.Of(captioned.Id).Where(block => block.Kind is LearningDataKind.CaptionPresence)];
        Assert.Equal(2, look.Captioned);
        Assert.Equal([0, 1, 2], shown.Select(block => block.Chunk));
        Assert.True(shown[0].TryRead(out LearningDataPart? first));
        Assert.Equal([CaptionPresence.Hidden, CaptionPresence.Shown, CaptionPresence.Shown, CaptionPresence.Hidden], first.Captions[4..8].ToArray());
        Assert.Equal(100, shown[2].TryRead(out LearningDataPart? last) ? last.Count : -1);
        Assert.DoesNotContain(harness.Data.Of(without.Id), block => block.Kind is LearningDataKind.CaptionPresence);
        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);
    }

    [Fact(DisplayName = "BR-CD-038: with whether captions are shown a recording is given when each caption line starts and its kind, out of the same record read once")]
    public async Task ARecordingIsGivenItsCaptionLinesOutOfTheSameRecord()
    {
        Recording captioned = harness.Ended(40, 7636);
        captioned.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(captioned, TimeSpan.FromSeconds(1300)));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.FromSeconds(10), [Cue(15.5, shown: true)], [Line(15.5, "♬〜"), Line(700, "架空の台詞")]);

        await harness.Job().LookAsync(Cancel);

        Assert.Equal([(0, 1), (1, 1), (2, 0)], Lines(captioned).Select(part => (part.Index, part.Count)));
        Assert.Equal(new CaptionLineStart(TimeSpan.FromSeconds(5.5), CaptionLineKind.SongMark), Lines(captioned)[0].CaptionLines[0]);
        Assert.Equal(new CaptionLineStart(TimeSpan.FromSeconds(690), CaptionLineKind.Words), Lines(captioned)[1].CaptionLines[0]);
        Assert.Contains(harness.Data.Of(captioned.Id), block => block.Kind is LearningDataKind.CaptionPresence);
        Assert.Equal([captioned.Id], harness.Captions.Asked);
    }

    [Fact(DisplayName = "BR-CD-038: a recording given whether captions are shown before is given its caption lines alone, its file never opened and what it holds left as it is")]
    public async Task ARecordingGivenBeforeIsGivenItsCaptionLinesAlone()
    {
        Recording before = harness.Ended(40, 7637, withAFile: false);
        before.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(before, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[before.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)], [Line(2, "♬〜")]);
        LearningDataBlock presence = LearningDataBlock.Of(before.Id, LearningDataPart.OfCaptions(0, [0, 0]), ExtractionVersion.Current, Now.AddSeconds(-30));
        await harness.Data.KeepAsync(presence, Cancel);
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);

        Assert.Equal((1, null), (look.Captioned, look.Began));
        Assert.Same(presence, Assert.Single(harness.Data.Of(before.Id), block => block.Kind is LearningDataKind.CaptionPresence));
        Assert.Equal([new CaptionLineStart(TimeSpan.FromSeconds(2), CaptionLineKind.SongMark)], Assert.Single(Lines(before)).CaptionLines.ToArray());
        Assert.Equal((0, 1), ((await job.LookAsync(Cancel)).Captioned, harness.Captions.Asked.Count));
        Assert.Empty(harness.Reader.Asked);
    }

    [Fact(DisplayName = "BR-CD-038: a recording without captions is given a chunk with no caption line in it, without asking for a record, and is not looked at again")]
    public async Task ARecordingWithoutCaptionsIsGivenAChunkWithoutLines()
    {
        Recording without = harness.Ended(40, 7638);
        without.Caption(CaptionState.Absent, null, Now.AddMinutes(-30));
        harness.Records.Hold(Read(without, TimeSpan.FromSeconds(1300)));
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);

        LearningDataBlock given = Assert.Single(harness.Data.Of(without.Id));
        Assert.Equal((1, LearningDataKind.CaptionLines, 0), (look.Captioned, given.Kind, given.Chunk));
        Assert.Equal(0, Assert.Single(Lines(without)).Count);
        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);
        Assert.Empty(harness.Captions.Asked);
    }

    [Fact(DisplayName = "BR-CD-038: a recording whose record of captions went, and with it its captions, keeps the caption lines it was given")]
    public async Task ARecordingWhoseCaptionsWentKeepsItsLines()
    {
        Recording captioned = harness.Ended(40, 7639);
        captioned.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(captioned, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)], [Line(2, "♬〜")]);
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);

        captioned.Caption(CaptionState.Absent, null, Now.AddMinutes(30));
        harness.Captions.Kept.Clear();

        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);
        Assert.Equal(1, Assert.Single(Lines(captioned)).Count);
    }

    [Fact(DisplayName = "BR-CD-038: a record of the old version that kept no text gives no line and is not read again, until its captions are taken again with their text")]
    public async Task ARecordWithoutTextGivesNoLineUntilItIsTakenAgain()
    {
        Recording captioned = harness.Ended(40, 7640);
        captioned.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(captioned, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)]);
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        LearningBacklogJob job = harness.Job(clock: clock);

        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
        Assert.Equal(0, Assert.Single(Lines(captioned)).Count);
        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);

        clock.Turn(TimeSpan.FromMinutes(5));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)], [Line(2, "♬〜")]);
        captioned.Caption(CaptionState.Ready, 2, clock.GetUtcNow().UtcDateTime);

        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
        Assert.Equal(1, Assert.Single(Lines(captioned)).Count);
    }

    [Theory(DisplayName = "BR-CD-038: a record of captions that cannot be read, or places its lines nowhere, is passed over with one line in the log, the recordings after it are still given theirs and read, and it is given its own once it can be")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordOfCaptionsThatBreaksIsPassedOver(bool placedNowhere)
    {
        Recording broken = Captioned(harness.Ended(40, 7642));
        Recording after = Captioned(harness.Ended(50, 7643));
        Recording waiting = harness.Ended(60, 7644);
        CaptionRecord whole = harness.Captions.Kept[broken.Id];
        harness.Captions.Kept[broken.Id] = new CaptionRecord(1440, 1080, placedNowhere ? TimeSpan.MinValue : TimeSpan.Zero, whole.Cues, whole.Lines);
        harness.Captions.OnceRead = placedNowhere ? null : id => RefuseToRead(id, broken);
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);
        await job.LookAsync(Cancel);
        harness.Reader.Release(waiting.Id);
        await LetGoAsync(job, waiting);
        await job.LookAsync(Cancel);

        Assert.Equal((1, waiting.Id), (look.Captioned, look.Began));
        Assert.Equal((0, 1), (Lines(broken).Length, Lines(after).Length));
        Assert.True(harness.Captions.Asked.Count(id => id.Equals(broken.Id)) > 1);
        (LogLevel level, string line, Exception? failure) = Assert.Single(harness.Log.Lines, line => line.Failure is not null);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(broken.Id.Wire, line, StringComparison.Ordinal);
        Assert.Equal(placedNowhere ? typeof(OverflowException) : typeof(IOException), failure?.GetType());

        harness.Captions.Kept[broken.Id] = whole;
        harness.Captions.OnceRead = null;

        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
        Assert.Equal(1, Assert.Single(Lines(broken)).Count);
    }

    [Fact(DisplayName = "BR-CD-038: a recording whose record of captions is gone or damaged is passed over, and the log says so once")]
    public async Task ARecordOfCaptionsThatIsNotThereIsToldOnce()
    {
        Recording gone = Captioned(harness.Ended(40, 7645));
        Recording after = Captioned(harness.Ended(50, 7646));
        CaptionRecord whole = harness.Captions.Kept[gone.Id];
        harness.Captions.Kept.Remove(gone.Id);
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);
        await job.LookAsync(Cancel);

        Assert.Equal((1, 0, 1), (look.Captioned, Lines(gone).Length, Lines(after).Length));
        (LogLevel level, string line, Exception? failure) = Assert.Single(harness.Log.Lines, line => line.Level is LogLevel.Warning);
        Assert.Equal((LogLevel.Warning, null), (level, failure));
        Assert.Contains(gone.Id.Wire, line, StringComparison.Ordinal);

        harness.Captions.Kept[gone.Id] = whole;

        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
    }

    [Fact(DisplayName = "BR-CD-038: captions taken again while the record before them is being read are read again at the next look")]
    public async Task CaptionsTakenAgainWhileTheyAreReadAreReadAgain()
    {
        Recording captioned = harness.Ended(40, 7641);
        captioned.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(captioned, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)]);
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        LearningBacklogJob job = harness.Job(clock: clock);
        harness.Captions.OnceRead = TakenAgain;

        await job.LookAsync(Cancel);

        Assert.Equal(0, Assert.Single(Lines(captioned)).Count);
        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
        Assert.Equal(1, Assert.Single(Lines(captioned)).Count);
        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);

        void TakenAgain(RecordingId id)
        {
            harness.Captions.OnceRead = null;
            clock.Turn(TimeSpan.FromSeconds(1));
            harness.Captions.Kept[id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)], [Line(2, "♬〜")]);
            captioned.Caption(CaptionState.Ready, 2, clock.GetUtcNow().UtcDateTime);
            clock.Turn(TimeSpan.FromSeconds(1));
        }
    }

    [Fact(DisplayName = "BR-CD-038: caption lines are kept at the time they are written, so that a recording detected while its captions were being read is detected again, and whether captions are shown at the time the reading began")]
    public async Task CaptionLinesAreKeptAtTheTimeTheyAreWritten()
    {
        Recording first = Captioned(harness.Ended(40, 7647));
        Recording second = Captioned(harness.Ended(50, 7648));
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        LearningBacklogJob job = harness.Job(clock: clock);
        harness.Captions.OnceRead = _ => clock.Turn(TimeSpan.FromMinutes(1));

        LearningBacklogLook look = await job.LookAsync(Cancel);

        Assert.Equal(2, look.Captioned);
        Assert.Equal([Now.AddMinutes(1), Now.AddMinutes(2)], WrittenAt(LearningDataKind.CaptionLines));
        Assert.Equal([Now, Now.AddMinutes(1)], WrittenAt(LearningDataKind.CaptionPresence));

        IEnumerable<DateTime> WrittenAt(LearningDataKind kind)
            => new[] { first, second }.Select(recording => Assert.Single(harness.Data.Of(recording.Id), block => block.Kind == kind).WrittenAt).Order();
    }

    [Fact(DisplayName = "BR-CD-038: captions taken after a recording was found to have none, and before its chunk without lines is written, are read at the next look")]
    public async Task CaptionsTakenAfterNoneWereFoundAreRead()
    {
        Recording late = harness.Ended(40, 7649);
        late.Caption(CaptionState.Absent, null, Now.AddMinutes(-30));
        harness.Records.Hold(Read(late, TimeSpan.FromSeconds(60)));
        Recording before = Captioned(harness.Ended(30, 7650));
        HandTurnedClock clock = new(new DateTimeOffset(Now, TimeSpan.Zero));
        LearningBacklogJob job = harness.Job(clock: clock);
        harness.Captions.OnceRead = TakenMeanwhile;

        await job.LookAsync(Cancel);

        Assert.Equal((0, 1), (Assert.Single(Lines(late)).Count, Assert.Single(Lines(before)).Count));
        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
        Assert.Equal(1, Assert.Single(Lines(late)).Count);
        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);

        void TakenMeanwhile(RecordingId id)
        {
            harness.Captions.OnceRead = null;
            clock.Turn(TimeSpan.FromSeconds(1));
            harness.Captions.Kept[late.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)], [Line(2, "♬〜")]);
            late.Caption(CaptionState.Ready, 2, clock.GetUtcNow().UtcDateTime);
            clock.Turn(TimeSpan.FromSeconds(1));
        }
    }

    [Fact(DisplayName = "whether captions are shown is not written outside spare time, nor for captions not kept")]
    public async Task WhetherCaptionsAreShownIsNotWrittenOutsideSpareTime()
    {
        Recording captioned = harness.Ended(40, 7627);
        captioned.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(captioned, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[captioned.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)]);
        Recording unkept = harness.Ended(30, 7635);
        unkept.Caption(CaptionState.Ready, 2, Now.AddMinutes(-20));
        harness.Records.Hold(Read(unkept, TimeSpan.FromSeconds(60)));
        LearningBacklogJob job = harness.Job();
        harness.Watching.Anyone = true;

        Assert.Equal(0, (await job.LookAsync(Cancel)).Captioned);
        Assert.Empty(harness.Data.Of(captioned.Id));

        harness.Watching.Anyone = false;

        Assert.Equal(1, (await job.LookAsync(Cancel)).Captioned);
        Assert.Empty(harness.Data.Of(unkept.Id));
    }

    private static async Task<bool> RefusedAsync(LearningBacklogJob job)
    {
        try
        {
            await job.LookAsync(Cancel);

            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static async Task<LearningBacklogLook> LetGoAsync(LearningBacklogJob job, Recording read)
        => await Eventually.Yields(
            async () => await job.LookAsync(Cancel),
            look => !read.Id.Equals(look.Reading),
            look => $"still reading {look.Reading?.Wire}",
            "the reading was never let go");

    private async Task<SpareTimeVerdict> OccupyAsync(string occupied)
    {
        switch (occupied)
        {
            case "recording":
                harness.BeingRecorded(7690);

                return SpareTimeVerdict.Recording;
            case "watching":
                harness.Watching.Anyone = true;

                return SpareTimeVerdict.Watching;
            case "a reservation soon":
                await harness.Reservations.AddAsync(ReservationFixtures.Planned(startAt: Now.AddMinutes(45), marginBefore: Margin.OfSeconds(20 * 60)), Cancel);

                return SpareTimeVerdict.ReservationSoon;
            default:
                throw new ArgumentOutOfRangeException(nameof(occupied), occupied, "Spare time is taken by recording, watching or a reservation soon.");
        }
    }

    private static LearningExtraction LeftPartwayBeforeTheEnd(Recording recording)
        => LearningExtraction.Rehydrate(
            recording.Id,
            LearningExtractionState.Partial,
            ExtractionVersion.Current,
            TimeSpan.FromSeconds(300),
            [new LearningDataGap(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(30))],
            null,
            null,
            0,
            ProgrammeCopy.Of(recording, null),
            recording.StartedAtActual,
            recording.StartedAtActual.AddSeconds(30));

    private static LearningExtraction Spent(Recording recording)
        => LearningExtraction.Rehydrate(
            recording.Id,
            LearningExtractionState.Failed,
            ExtractionVersion.Current,
            TimeSpan.Zero,
            [],
            null,
            new ExtractionFailureDetail(ExtractionFailure.Other, "it stopped"),
            LearningExtraction.MostRetries + 1,
            ProgrammeCopy.Of(recording, null),
            Now.AddMinutes(-5),
            Now.AddMinutes(-1));

    private static LearningExtraction Read(Recording recording, TimeSpan through)
        => LearningExtraction.Rehydrate(
            recording.Id,
            LearningExtractionState.Done,
            ExtractionVersion.Current,
            through,
            [],
            null,
            null,
            0,
            ProgrammeCopy.Of(recording, null),
            Now.AddMinutes(-5),
            Now.AddMinutes(-1));

    private Recording Captioned(Recording recording)
    {
        recording.Caption(CaptionState.Ready, 2, Now.AddMinutes(-30));
        harness.Records.Hold(Read(recording, TimeSpan.FromSeconds(60)));
        harness.Captions.Kept[recording.Id] = new CaptionRecord(1440, 1080, TimeSpan.Zero, [Cue(2, shown: true)], [Line(2, "♬〜")]);

        return recording;
    }

    private static void RefuseToRead(RecordingId asked, Recording broken)
    {
        if (asked.Equals(broken.Id))
        {
            throw new IOException("The record could not be read.");
        }
    }

    private LearningDataPart[] Lines(Recording recording)
        => [.. harness.Data.Of(recording.Id).Where(block => block.Kind is LearningDataKind.CaptionLines).Select(block => block.TryRead(out LearningDataPart? part) ? part : null).OfType<LearningDataPart>()];

    private static CaptionLine Line(double seconds, string? text) => new((long)(seconds * CaptionCue.Hertz), text);

    private static CaptionCue Cue(double seconds, bool shown)
        => new((long)(seconds * CaptionCue.Hertz), shown ? new CaptionPlacement(0, 900, 100, 40, new byte[] { 0x89, 1 }) : null);

    private static readonly ExtractionVersion Reduced = ExtractionVersion.CurrentFromReducedCopy;

    [Fact(DisplayName = "in spare time a reduced copy is imported before any recording is read, its record reading with the version of a reduced copy and the copy of the programme its rows give")]
    public async Task InSpareTimeACopyIsImportedBeforeAnyRecordingIsRead()
    {
        harness.Ended(40, 7701);
        CopyDescription copied = harness.Copied("one");
        LearningBacklogJob job = harness.Job();

        LearningBacklogLook look = await job.LookAsync(Cancel);

        Assert.Equal((copied.Id, null, copied.Id), (look.Importing, look.Began, look.Reading));
        LearningExtraction record = Assert.IsType<LearningExtraction>(harness.Records.Row(copied.Id));
        Assert.Equal((LearningExtractionState.Reading, Reduced), (record.State, record.Version));
        Assert.Equal(ReducedCopyReader.Read(harness.Copies.Under("one")).Copy?.Programme, record.Programme);
        await Eventually.Happens(() => !harness.Importer.Asked.IsEmpty, "the import never began");
        Assert.Equal(copied.Id, Assert.Single(harness.Importer.Asked).Id);
        Assert.Empty(harness.Reader.Asked);
    }

    [Fact(DisplayName = "one copy or recording at a time: a recording is read once the import before it has settled")]
    public async Task ARecordingIsReadOnceTheImportBeforeItHasSettled()
    {
        Recording recording = harness.Ended(40, 7702);
        CopyDescription copied = harness.Copied("one");
        LearningBacklogJob job = harness.Job();
        await job.LookAsync(Cancel);

        LearningBacklogLook meanwhile = await job.LookAsync(Cancel);

        Assert.Equal((null, null, copied.Id), (meanwhile.Importing, meanwhile.Began, meanwhile.Reading));
        Assert.Null(harness.Records.Row(recording.Id));

        harness.Importer.Release(copied.Id);
        LearningBacklogLook after = await Eventually.Yields(
            async () => await job.LookAsync(Cancel),
            look => look.Began is not null,
            look => $"still on {look.Reading?.Wire}",
            "the recording was never read");

        Assert.Equal((LearningExtractionState.Done, Reduced), (harness.Records.Row(copied.Id)?.State, harness.Records.Row(copied.Id)?.Version));
        Assert.Equal(recording.Id, after.Began);
        Assert.Single(harness.Records.All(), record => record.State is LearningExtractionState.Reading);
    }

    [Fact(DisplayName = "as many recordings are imported as there are copies, and a second start imports none of them again")]
    public async Task AsManyAreImportedAsThereAreCopiesAndASecondStartImportsNone()
    {
        harness.Importer.ReleasesAtOnce = true;
        CopyDescription[] copied = [harness.Copied("a"), harness.Copied("b"), harness.Copied("c")];

        await LookUntilIdleAsync(harness.Job());

        Assert.Equal(copied.Select(copy => copy.Id.Value).Order(), harness.Importer.Asked.Select(copy => copy.Id.Value).Order());
        Assert.All(copied, copy => Assert.Equal((LearningExtractionState.Done, Reduced), (harness.Records.Row(copy.Id)?.State, harness.Records.Row(copy.Id)?.Version)));

        int saves = harness.Records.Saves;
        LearningBacklogJob restarted = harness.Job();
        LearningBacklogLook look = await restarted.LookAsync(Cancel);

        Assert.Equal((null, null), (look.Importing, look.Reading));
        Assert.Equal(3, harness.Importer.Asked.Count);
        Assert.Equal(3, harness.Records.All().Count);
        Assert.Equal(saves, harness.Records.Saves);
    }

    [Fact(DisplayName = "a copy of a recording whose row and file are kept is read again from the file once it is imported")]
    public async Task ACopyOfARecordingStillKeptIsReadAgainFromItsFile()
    {
        Recording recording = harness.Ended(40, 7703);
        harness.Copied("kept", recording);
        LearningBacklogJob job = harness.Job();

        Assert.Equal(recording.Id, (await job.LookAsync(Cancel)).Importing);

        harness.Importer.Release(recording.Id);
        LearningBacklogLook after = await Eventually.Yields(
            async () => await job.LookAsync(Cancel),
            look => look.Began is not null,
            look => $"still on {look.Reading?.Wire}",
            "the recording was never read again");

        Assert.Equal(recording.Id, after.Began);
        Assert.Equal((LearningExtractionState.Reading, ExtractionVersion.Current), (harness.Records.Row(recording.Id)?.State, harness.Records.Row(recording.Id)?.Version));
        await Eventually.Happens(() => !harness.Reader.Asked.IsEmpty, "the reader was asked to read the recording");
        Assert.Equal(recording.Id, Assert.Single(harness.Reader.Asked).Id);
    }

    [Fact(DisplayName = "a copy of a recording whose data was already read from its file is not imported")]
    public async Task ACopyOfARecordingAlreadyReadIsNotImported()
    {
        Recording recording = harness.Ended(40, 7704);
        LearningExtraction read = LearningExtraction.Waiting(recording.Id, ProgrammeCopy.Of(recording, null), Now);
        read.Read(ExtractionVersion.Current, Now);
        read.Finish(Now);
        harness.Records.Hold(read);
        harness.Copied("read", recording);

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((null, null, null), (look.Importing, look.Began, look.Reading));
        Assert.Empty(harness.Importer.Asked);
        Assert.Equal((LearningExtractionState.Done, ExtractionVersion.Current), (harness.Records.Row(recording.Id)?.State, harness.Records.Row(recording.Id)?.Version));
    }

    [Fact(DisplayName = "a copy of another shape or lacking a file is not imported, and the rest are")]
    public async Task ACopyOfAnotherShapeOrLackingAFileIsNotImported()
    {
        harness.Importer.ReleasesAtOnce = true;
        CopyDescription whole = harness.Copied("whole");
        CopyDescription lacking = harness.Copied("lacking", null, ReducedCopy.Frames);
        CopyDescription other = new() { Shape = "another-shape" };
        ReducedCopies.Write(harness.Copies.Root, "other", other);

        await LookUntilIdleAsync(harness.Job());

        Assert.Equal(whole.Id, Assert.Single(harness.Importer.Asked).Id);
        Assert.Null(harness.Records.Row(lacking.Id));
        Assert.Null(harness.Records.Row(other.Id));
    }

    [Fact(DisplayName = "a copy whose probe gives a time no file's clock could hold is not imported, and the look goes on to the next copy")]
    public async Task ACopyWithATimeOutOfReachIsPassedOver()
    {
        harness.Importer.ReleasesAtOnce = true;
        CopyDescription vast = new() { FileBegins = "1e30" };
        CopyDescription far = new() { PictureBegins = "1e13", SoundBegins = "1e13" };
        ReducedCopies.Write(harness.Copies.Root, "a-vast", vast);
        ReducedCopies.Write(harness.Copies.Root, "b-far", far);
        CopyDescription whole = harness.Copied("c-whole");

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(whole.Id, look.Importing);
        Assert.Null(harness.Records.Row(vast.Id));
        Assert.Null(harness.Records.Row(far.Id));
    }

    [Fact(DisplayName = "a copy that failed to import is not tried again until the next start, and is tried again then")]
    public async Task ACopyThatFailedIsTriedAgainAtTheNextStart()
    {
        harness.Importer.ReleasesAtOnce = true;
        harness.Importer.Fails = true;
        CopyDescription copied = harness.Copied("failing");

        await LookUntilIdleAsync(harness.Job());

        Assert.Single(harness.Importer.Asked);
        Assert.Equal((LearningExtractionState.Failed, 1), (harness.Records.Row(copied.Id)?.State, harness.Records.Row(copied.Id)?.Failures));

        harness.Importer.Fails = false;
        await LookUntilIdleAsync(harness.Job());

        Assert.Equal(2, harness.Importer.Asked.Count);
        Assert.Equal(LearningExtractionState.Done, harness.Records.Row(copied.Id)?.State);
    }

    [Fact(DisplayName = "outside spare time no copy is imported")]
    public async Task OutsideSpareTimeNoCopyIsImported()
    {
        harness.BeingRecorded(7705);
        CopyDescription copied = harness.Copied("waiting");

        LearningBacklogLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal((SpareTimeVerdict.Recording, null), (look.Verdict, look.Importing));
        Assert.Null(harness.Records.Row(copied.Id));
    }

    [Fact(DisplayName = "with no directory to import from, no copy is imported and the recordings are read as before")]
    public async Task WithNoDirectoryNoCopyIsImported()
    {
        Recording recording = harness.Ended(40, 7706);
        harness.Copied("unread");

        LearningBacklogLook look = await harness.Job(import: LearningImportSettings.None).LookAsync(Cancel);

        Assert.Equal((null, recording.Id), (look.Importing, look.Began));
        Assert.Single(harness.Records.All());
    }

    [Fact(DisplayName = "nothing on the shelf of copies is written, moved or removed")]
    public async Task NothingOnTheShelfIsTouched()
    {
        harness.Importer.ReleasesAtOnce = true;
        harness.Copied("a");
        harness.Copied("b", null, ReducedCopy.Corners);
        IReadOnlyList<string> before = harness.Copies.Snapshot();

        await LookUntilIdleAsync(harness.Job());

        Assert.Equal(before, harness.Copies.Snapshot());
    }

    private static async Task LookUntilIdleAsync(LearningBacklogJob job)
    {
        for (int look = 0; look < 50; look++)
        {
            LearningBacklogLook looked = await job.LookAsync(Cancel);

            if (looked is { Reading: null, Importing: null, Began: null })
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }

        Assert.Fail("the look never came to rest");
    }
}

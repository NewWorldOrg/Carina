using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using EventId = Carina.Domain.Programmes.EventId;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class WordsHearingJobTests
{
    private const string Announcing = "次回の架空の物語もお楽しみに";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly (double From, double Until)[] BothAdverts = [(99.7, 130.3), (129.7, 160.3)];

    [Fact(DisplayName = "BR-CD-032: the places in the adverts are heard one after another, with 0.3 seconds on either side, and what was heard is kept with the model")]
    public async Task TheAdvertsAreHeardOneAfterAnother()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);

        WordsHearingLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), look);
        Assert.Equal(BothAdverts, harness.Heard);
        Assert.All(harness.Detection.Words.All(), words => Assert.Equal((id, MadeUpSpeechModels.First.Name, "架空の声"), (words.RecordingId, words.Model, words.Text)));
        Assert.Equal([(100, 130), (130, 160)], harness.Detection.Words.All().Select(words => (Math.Round(words.Starts.TotalSeconds, 1), Math.Round(words.Ends.TotalSeconds, 1))));
        Assert.Equal((LogLevel.Information, 1), (Assert.Single(harness.Log.Lines).Level, harness.Log.Lines.Count));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-033: once words were heard the recording is detected again with them, and neither heard nor detected a third time")]
    public async Task WordsMakeTheDetectionAgain()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (asked, _) => Task.FromResult(WordsListened.Heard(asked.From > TimeSpan.FromSeconds(120) ? Announcing : string.Empty));
        double before = harness.Detection.Detections.Of(id)!.CmShare;

        await harness.Job().LookAsync(Cancel);
        RecordingDetection? again = await harness.DetectAsync(minutesLater: 2);

        Assert.Equal(id, again?.RecordingId);
        Assert.Equal(before / 2, again!.CmShare, 3);
        Assert.Null(await harness.DetectAsync(minutesLater: 3));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await harness.Job().LookAsync(Cancel));
        Assert.Null(await harness.DetectAsync(minutesLater: 4));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await harness.Job().LookAsync(Cancel));
        Assert.Equal(2, harness.Listener.Asked.Count);
    }

    [Fact(DisplayName = "BR-CD-032: a recording in which no words were heard is kept as heard, and is not detected again")]
    public async Task SilenceIsKeptAndChangesNothing()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard(" "));

        await harness.Job().LookAsync(Cancel);

        Assert.Equal(["", ""], harness.Detection.Words.All().Select(words => words.Text));
        Assert.Null(harness.Detection.Words.HearingOf(id)!.WordsAt);
        Assert.Null(await harness.DetectAsync());
    }

    [Fact(DisplayName = "BR-CD-032: once the model in use no longer hears what another heard, the recording is detected again without it, and only once")]
    public async Task WordsNoLongerHeardMakeTheDetectionAgain()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        double silent = harness.Detection.Detections.Of(id)!.CmShare;
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard(string.Empty));
        await harness.Detection.Words.KeepAsync(
            HeardWords.Of(id, new PlaceToHear(TimeSpan.FromSeconds(130), TimeSpan.FromSeconds(160), PlaceToHearReason.InAdverts), "another-model", Announcing, SegmentDetectionHarness.Now.AddDays(-1)),
            Cancel);

        await harness.Job().LookAsync(Cancel);
        RecordingDetection? again = await harness.DetectAsync(minutesLater: 2);

        Assert.Equal((id, silent), (again?.RecordingId, again?.CmShare));
        await harness.Job().LookAsync(Cancel);
        Assert.Null(await harness.DetectAsync(minutesLater: 3));
    }

    [Theory(DisplayName = "BR-CD-032: nothing is heard while a recording or a viewing goes on or a reservation is near")]
    [InlineData(true, false, false, SpareTimeVerdict.Recording)]
    [InlineData(false, true, false, SpareTimeVerdict.Watching)]
    [InlineData(false, false, true, SpareTimeVerdict.ReservationSoon)]
    public async Task NothingIsHeardWhileBusy(bool recording, bool watching, bool reservation, SpareTimeVerdict verdict)
    {
        using WordsHearingHarness harness = new();
        await harness.DetectedAsync(0);
        Busy(harness, recording, watching, reservation);

        Assert.Equal(new WordsHearingLook(verdict), await harness.Job().LookAsync(Cancel));
        Assert.Empty(harness.Listener.Asked);
    }

    [Theory(DisplayName = "BR-CD-032: a place being heard is dropped when a recording or a viewing begins, what was heard before stays, and later only the rest is heard")]
    [InlineData(true, SpareTimeVerdict.Recording)]
    [InlineData(false, SpareTimeVerdict.Watching)]
    public async Task APlaceIsDroppedWhenSomethingBegins(bool recording, SpareTimeVerdict verdict)
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = async (asked, token) =>
        {
            if (asked.From > TimeSpan.FromSeconds(120))
            {
                Busy(harness, recording, !recording, false);
                await Task.Delay(Timeout.Infinite, token);
            }

            return WordsListened.Heard("架空の声");
        };

        WordsHearingLook dropped = await harness.Job().LookAsync(Cancel);

        Assert.Equal((new WordsHearingLook(verdict, null, 1), 1), (dropped, harness.Listener.Stopped));
        Assert.Single(harness.Detection.Words.All());
        Assert.Null(harness.Detection.Words.HearingOf(id));

        Busy(harness, false, false, false);
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard(string.Empty));

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 1, true), await harness.Job().LookAsync(Cancel));
        Assert.Equal([.. BothAdverts, BothAdverts[1]], harness.Heard);
        Assert.NotNull(harness.Detection.Words.HearingOf(id)!.WordsAt);
        Assert.Empty(harness.Job().PassedOver);
    }

    [Fact(DisplayName = "BR-CD-032: a reservation drawing near lets the place being heard end, and no other is begun")]
    public async Task AReservationDrawingNearLetsThePlaceEnd()
    {
        using WordsHearingHarness harness = new();
        await harness.DetectedAsync(0);
        harness.Listener.Answer = async (_, token) =>
        {
            Busy(harness, false, false, true);
            await Task.Delay(TimeSpan.FromMilliseconds(40), token);

            return WordsListened.Heard("架空の声");
        };

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.ReservationSoon, null, 1), await harness.Job().LookAsync(Cancel));
        Assert.Single(harness.Detection.Words.All());
    }

    [Fact(DisplayName = "BR-CD-032: the newest recording is heard first, and one whose file is gone is not")]
    public async Task TheNewestWithAFileIsHeardFirst()
    {
        using WordsHearingHarness harness = new() { Settings = new WordsHearingSettings { AtMostALook = 1, WhileHearing = TimeSpan.FromMilliseconds(5) } };
        RecordingId older = await harness.DetectedAsync(9);
        RecordingId newer = await harness.DetectedAsync(2);
        await harness.DetectedAsync(1, withAFile: false);
        WordsHearingJob job = harness.Job();

        Assert.Equal(
            [newer, older, null],
            new[] { (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording });
    }

    [Fact(DisplayName = "a recording under a root this process does not mount is not heard, though a file of its name is there, and the next one is")]
    public async Task ARecordingUnderARootNotMountedIsNotHeard()
    {
        using WordsHearingHarness harness = new() { Settings = new WordsHearingSettings { AtMostALook = 1, WhileHearing = TimeSpan.FromMilliseconds(5) } };
        RecordingId mounted = await harness.DetectedAsync(9);
        await harness.DetectedAsync(2, under: WordsHearingHarness.Unmounted);
        WordsHearingJob job = harness.Job();

        Assert.Equal(
            [mounted, null],
            new[] { (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording });
    }

    [Fact(DisplayName = "BR-CD-032: a place that could not be heard is passed by, the others are heard, the recording is detected again with their words, and one line tells how many failed and why")]
    public async Task AFailedPlaceDoesNotKeepTheOthersFromBeingHeard()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (asked, _) => Task.FromResult(asked.From < TimeSpan.FromSeconds(120) ? WordsListened.Failed("whisper exited 3") : WordsListened.Heard(Announcing));

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 1, true), await harness.Job().LookAsync(Cancel));
        Assert.Equal(BothAdverts, harness.Heard);
        Assert.Equal([Announcing], harness.Detection.Words.All().Select(words => words.Text));
        Assert.Equal(1, harness.Detection.Words.HearingOf(id)!.FailedPlaces);
        Assert.Equal(id, (await harness.DetectAsync(minutesLater: 2))?.RecordingId);
        (LogLevel level, string line, Exception? cause) = Assert.Single(harness.Log.Lines);
        Assert.Equal((LogLevel.Warning, null), (level, cause));
        Assert.Contains("1 of 2 place(s)", line, StringComparison.Ordinal);
        Assert.Contains("whisper exited 3", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-032: the first of several failures is told, with what broke off, and the recording is not looked at again before the app starts again")]
    public async Task TheFirstOfSeveralFailuresIsTold()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (asked, _) => asked.From < TimeSpan.FromSeconds(120) ? throw new IOException("no room is left") : Task.FromResult(WordsListened.Failed("whisper exited 3"));
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await job.LookAsync(Cancel));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        Assert.Equal((2, 2), (harness.Listener.Asked.Count, harness.Detection.Words.HearingOf(id)!.FailedPlaces));
        Assert.Empty(harness.Detection.Words.All());
        Assert.Null(await harness.DetectAsync(minutesLater: 2));
        (LogLevel level, string line, Exception? cause) = Assert.Single(harness.Log.Lines);
        Assert.Equal((LogLevel.Error, typeof(IOException)), (level, cause?.GetType()));
        Assert.Contains("2 of 2 place(s)", line, StringComparison.Ordinal);
        Assert.DoesNotContain("whisper exited 3", line, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "BR-CD-032: once the app has started again only the place that failed is heard once more, and no more after that")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedPlaceIsTriedOnceMoreAfterTheAppStartsAgain(bool heardThen)
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (asked, _) => Task.FromResult(asked.From < TimeSpan.FromSeconds(120) ? WordsListened.Failed("whisper exited 3") : WordsListened.Heard("架空の声"));
        await harness.Job().LookAsync(Cancel);

        if (heardThen)
        {
            harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard("架空の声"));
        }

        WordsHearingJob again = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, heardThen ? 1 : 0, true), await again.LookAsync(Cancel));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await again.LookAsync(Cancel));
        Assert.Equal([.. BothAdverts, BothAdverts[0]], harness.Heard);
        Assert.Equal(heardThen ? 0 : 1, harness.Detection.Words.HearingOf(id)!.FailedPlaces);
    }

    [Fact(DisplayName = "BR-CD-032: a place that failed before something began is not tried again when the rest is heard, and is still told")]
    public async Task AFailedPlaceIsRememberedOverAnInterruption()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (_, _) =>
        {
            Busy(harness, true, false, false);

            return Task.FromResult(WordsListened.Failed("whisper exited 3"));
        };
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Recording), await job.LookAsync(Cancel));
        Assert.Empty(harness.Log.Lines);
        Assert.Null(harness.Detection.Words.HearingOf(id));

        Busy(harness, false, false, false);
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard("架空の声"));

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 1, true), await job.LookAsync(Cancel));
        Assert.Equal(BothAdverts, harness.Heard);
        Assert.Equal(1, harness.Detection.Words.HearingOf(id)!.FailedPlaces);
        Assert.Equal(LogLevel.Warning, Assert.Single(harness.Log.Lines).Level);
    }

    [Fact(DisplayName = "BR-CD-032: when the program goes missing the job stops with one line, and no recording is taken for heard")]
    public async Task WhenTheProgramGoesMissingTheJobStops()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (_, _) =>
        {
            harness.Listener.IsReady = false;

            return Task.FromResult(WordsListened.Failed("whisper could not be started"));
        };
        WordsHearingJob job = harness.Job();

        await job.StartAsync(Cancel);
        await job.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Single(harness.Listener.Asked);
        Assert.Null(harness.Detection.Words.HearingOf(id));
        Assert.Equal(LogLevel.Information, Assert.Single(harness.Log.Lines).Level);
    }

    [Fact(DisplayName = "BR-CD-032: learning data that cannot be read passes the recording over with what failed until the app starts again")]
    public async Task LearningDataThatCannotBeReadPassesTheRecordingOver()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(1);
        harness.Detection.Worklist.Unreadable.Add(id);
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id), await job.LookAsync(Cancel));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        Assert.Equal([id], job.PassedOver);
        (LogLevel level, _, Exception? cause) = Assert.Single(harness.Log.Lines);
        Assert.Equal((LogLevel.Error, typeof(InvalidDataException)), (level, cause?.GetType()));
    }

    [Fact(DisplayName = "BR-CD-032: a detection made after the hearing asks for the places again, only those not heard yet are heard, and with nothing new to hear all falls quiet")]
    public async Task ALaterDetectionAsksForTheRest()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0, cuts: [60, 100, 130, 160, 200]);
        WordsHearingJob job = harness.Job();
        await job.LookAsync(Cancel);
        await harness.DetectAsync(minutesLater: 2);
        DateTime? words = harness.Detection.Words.HearingOf(id)!.WordsAt;

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await job.LookAsync(Cancel));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        Assert.Null(await harness.DetectAsync(minutesLater: 3));
        Assert.Equal((words, BothAdverts.Length), (harness.Detection.Words.HearingOf(id)!.WordsAt, harness.Listener.Asked.Count));

        ProgrammeCopy copy = harness.Detection.Records.Row(id)!.Programme;
        DateTime ends = copy.ProgrammeEndsAt!.Value;
        harness.Detection.Guide.Programmes.Add(Programme.Rehydrate(
            new ProgrammeId(copy.NetworkId, copy.ServiceId, new EventId(7)), new TransportStreamId(50_001), ends, ends.AddMinutes(30), "次の番組", string.Empty, isShadow: false, ends));
        harness.Detection.ReadAgain(id, minutesLater: 4);
        await harness.DetectAsync(minutesLater: 5);

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), await job.LookAsync(Cancel));
        Assert.Equal([.. BothAdverts, (59.7, 100.3), (159.7, 200.3)], harness.Heard);
        Assert.Equal([LogLevel.Information, LogLevel.Information], harness.Log.Lines.Select(line => line.Level));
    }

    [Fact(DisplayName = "BR-CD-032: without the program one line is written and nothing is heard, and the recordings are detected all the same")]
    public async Task WithoutTheProgramNothingIsHeard()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.IsReady = false;
        WordsHearingJob job = harness.Job();

        await job.StartAsync(Cancel);
        await job.ExecuteTask!;

        Assert.Equal(LogLevel.Information, Assert.Single(harness.Log.Lines).Level);
        Assert.Empty(harness.Listener.Asked);
        Assert.NotNull(harness.Detection.Detections.Of(id));
    }

    [Fact(DisplayName = "BR-CD-032: with no speech model this machine can run one line is written and the job ends")]
    public async Task WithNoModelToRunTheJobEnds()
    {
        using WordsHearingHarness harness = new() { Models = new SpeechModels([MadeUpSpeechModels.Of("first", runsHere: false)]) };
        await harness.DetectedAsync(0);
        WordsHearingJob job = harness.Job();

        await job.StartAsync(Cancel);
        await job.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(LogLevel.Information, Assert.Single(harness.Log.Lines).Level);
        Assert.Empty(harness.Listener.Asked);
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: while no model is in use no recording is looked for, and once one comes the hearing begins without the app starting again")]
    public async Task TheHearingBeginsOnceAModelComes()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Standings.InUse = null;
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        Assert.Equal((0, 0), (harness.Detection.Hearings.Asked, harness.Listener.Asked.Count));

        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.First, true);

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), await job.LookAsync(Cancel));
    }

    [Fact(DisplayName = "BR-CD-032: a model that comes into use during a place keeps what the one before heard there, leaves the recording unfinished, and hears every place itself at the next look")]
    public async Task AModelThatComesIntoUseDuringAPlaceStartsOver()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (_, _) =>
        {
            harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.Second, true);

            return Task.FromResult(WordsListened.Heard("架空の声"));
        };
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, null, 1), await job.LookAsync(Cancel));
        Assert.Equal([MadeUpSpeechModels.First.Name], harness.Detection.Words.All().Select(words => words.Model));
        Assert.Null(harness.Detection.Words.HearingOf(id));

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), await job.LookAsync(Cancel));
        Assert.Equal([MadeUpSpeechModels.First, MadeUpSpeechModels.Second, MadeUpSpeechModels.Second], harness.Listener.With);
        Assert.Equal(MadeUpSpeechModels.Second.Name, harness.Detection.Words.HearingOf(id)!.Model);
    }

    [Theory(DisplayName = "BR-CD-032: a model that goes out of use during the last place, whether it heard the place or failed at it, does not finish the recording and records no failure")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AModelThatGoesOutOfUseDuringTheLastPlaceFinishesNothing(bool hears)
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (asked, _) =>
        {
            bool isLast = asked.From > TimeSpan.FromSeconds(120);
            harness.Standings.InUse = isLast ? null : harness.Standings.InUse;

            return Task.FromResult(isLast && !hears ? WordsListened.Failed("whisper exited 3") : WordsListened.Heard("架空の声"));
        };
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, null, hears ? 2 : 1), await job.LookAsync(Cancel));
        Assert.Null(harness.Detection.Words.HearingOf(id));
        Assert.Empty(harness.Log.Lines);

        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.First, true);
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard("架空の声"));

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, hears ? 0 : 1, true), await job.LookAsync(Cancel));
        Assert.Equal(0, harness.Detection.Words.HearingOf(id)!.FailedPlaces);
    }

    [Fact(DisplayName = "BR-CD-032: a place one model failed at is heard by the next, and by the first once more when it comes back")]
    public async Task APlaceOneModelFailedAtIsHeardByTheNext()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Failed("whisper exited 3"));
        WordsHearingJob job = harness.Job();
        await job.LookAsync(Cancel);
        await job.LookAsync(Cancel);
        Assert.Equal(2, harness.Listener.Asked.Count);

        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard("架空の声"));
        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.Second, true);

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), await job.LookAsync(Cancel));
        Assert.Equal(0, harness.Detection.Words.HearingOf(id)!.FailedPlaces);

        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.First, true);

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), await job.LookAsync(Cancel));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: while the model chosen has not come, the one in its place hears only recordings no model has finished, and the model chosen then hears them all")]
    public async Task TheModelInItsPlaceHearsOnlyWhatNoModelFinished()
    {
        using WordsHearingHarness harness = new();
        RecordingId finished = await harness.DetectedAsync(0);
        await harness.Detection.Words.FinishAsync(
            RecordingHearing.Finished(finished, SegmentDetectionHarness.Now.AddDays(-1), "a model of an earlier version", [], 1, SegmentDetectionHarness.Now),
            Cancel);
        RecordingId never = await harness.DetectedAsync(3);
        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.First, false);
        WordsHearingJob job = harness.Job();

        Assert.Equal((never, null), ((await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording));

        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.Second, true);

        Assert.Equal((finished, never, null), ((await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording));
    }

    [Fact(DisplayName = "BR-CD-032: going to another model and back detects the recording again with what the model in use hears, hears nothing twice, and falls quiet after one detection each time")]
    public async Task GoingToAnotherModelAndBackFallsQuiet()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        double silent = harness.Detection.Detections.Of(id)!.CmShare;
        HandTurnedClock clock = new(new DateTimeOffset(WordsHearingHarness.HeardAt));
        WordsHearingJob job = harness.Job(clock);
        harness.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard(
            harness.Standings.InUse!.Model == MadeUpSpeechModels.First && harness.Listener.Asked.Count is 2 ? Announcing : string.Empty));

        Assert.Equal(silent / 2, await SettledAsync(), 3);

        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.Second, true);
        Assert.Equal(silent, await SettledAsync(), 3);

        harness.Standings.InUse = new SpeechModelInUse(MadeUpSpeechModels.First, true);
        Assert.Equal(silent / 2, await SettledAsync(), 3);
        Assert.Equal(4, harness.Listener.Asked.Count);

        async Task<double> SettledAsync()
        {
            await job.LookAsync(Cancel);
            double share = (await DetectAsync())!.CmShare;

            Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await job.LookAsync(Cancel));
            Assert.Null(await DetectAsync());
            Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));

            return share;
        }

        async Task<RecordingDetection?> DetectAsync()
        {
            clock.Turn(TimeSpan.FromMinutes(1));
            RecordingDetection? detected = await harness.DetectAsync((int)(clock.GetUtcNow().UtcDateTime - SegmentDetectionHarness.Now).TotalMinutes);
            clock.Turn(TimeSpan.FromMinutes(1));

            return detected;
        }
    }

    [Fact(DisplayName = "BR-CD-032: the job hears what waits by itself, and stopping the app drops the place being heard")]
    public async Task TheJobRunsByItself()
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Listener.Answer = async (asked, token) =>
        {
            if (asked.From > TimeSpan.FromSeconds(120))
            {
                second.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }

            return WordsListened.Heard("架空の声");
        };
        WordsHearingJob job = harness.Job();

        await job.StartAsync(Cancel);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await job.StopAsync(Cancel);

        Assert.Equal((1, 1), (harness.Listener.Stopped, harness.Detection.Words.All().Count));
        Assert.Null(harness.Detection.Words.HearingOf(id));
        Assert.Empty(job.PassedOver);
    }

    private static void Busy(WordsHearingHarness harness, bool recording, bool watching, bool reservation)
    {
        harness.Detection.Recording = recording;
        harness.Detection.Watching = watching;
        harness.Detection.NextReservationStartsAt = reservation ? SegmentDetectionHarness.Now.AddMinutes(5) : null;
    }
}

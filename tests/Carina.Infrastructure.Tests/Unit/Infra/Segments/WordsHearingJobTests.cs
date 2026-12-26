using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Logging;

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
        Assert.All(harness.Detection.Words.All(), words => Assert.Equal((id, harness.Settings.ModelName, "架空の声"), (words.RecordingId, words.Model, words.Text)));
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

    [Fact(DisplayName = "BR-CD-032: a recording that could not be heard is told once and passed over until the app starts again, and the next is heard")]
    public async Task ARecordingThatCouldNotBeHeardIsPassedOver()
    {
        using WordsHearingHarness harness = new();
        RecordingId older = await harness.DetectedAsync(2);
        RecordingId newer = await harness.DetectedAsync(1);
        Queue<WordsListened> answers = new([WordsListened.Failed("whisper exited 3"), WordsListened.Heard("架空の声"), WordsListened.Heard("架空の声")]);
        harness.Listener.Answer = (_, _) => Task.FromResult(answers.Dequeue());
        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, newer), await job.LookAsync(Cancel));
        Assert.Equal([newer], job.PassedOver);
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, older, 2, true), await job.LookAsync(Cancel));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        (LogLevel level, string line, Exception? failure) = harness.Log.Lines[0];
        Assert.Equal((LogLevel.Warning, null), (level, failure));
        Assert.Contains("whisper exited 3", line, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "BR-CD-032: a listening that breaks off, or learning data that cannot be read, passes the recording over with what failed")]
    [InlineData(false, typeof(IOException))]
    [InlineData(true, typeof(InvalidDataException))]
    public async Task WhatBreaksOffIsPassedOverWithItsFailure(bool unreadable, Type failure)
    {
        using WordsHearingHarness harness = new();
        RecordingId id = await harness.DetectedAsync(1);
        harness.Listener.Answer = (_, _) => throw new IOException("no room is left");

        if (unreadable)
        {
            harness.Detection.Worklist.Unreadable.Add(id);
        }

        WordsHearingJob job = harness.Job();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id), await job.LookAsync(Cancel));
        Assert.Equal([id], job.PassedOver);
        (LogLevel level, _, Exception? cause) = Assert.Single(harness.Log.Lines);
        Assert.Equal((LogLevel.Error, failure), (level, cause?.GetType()));
    }

    [Fact(DisplayName = "BR-CD-032: without the program or its model one line is written and nothing is heard, and the recordings are detected all the same")]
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

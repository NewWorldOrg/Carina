using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SponsorLettersJobTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly TimeSpan Between = TimeSpan.FromSeconds(110);

    private static readonly (double From, double Until)[] BothPlaces = [(100.3, 114.7), (115.3, 129.7)];

    [Fact(DisplayName = "BR-CD-037: the places in the adverts are looked at one after another, 0.3 seconds inside their ends, and what was seen is kept with the version of the reader")]
    public async Task ThePlacesAreLookedAtOneAfterAnother()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Reader.Answer = (asked, _) => Task.FromResult(SponsorLettersRead.Read(asked.From > Between));

        SponsorLettersLook look = await harness.Job().LookAsync(Cancel);

        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 2, true), look);
        Assert.Equal(BothPlaces, harness.Read);
        Assert.All(harness.Detection.Sightings.All(), seen => Assert.Equal((id, SponsorLetters.Version), (seen.RecordingId, seen.ReaderVersion)));
        Assert.Equal([(100, 115, false), (115, 130, true)], harness.Detection.Sightings.All().Select(seen => (Math.Round(seen.Starts.TotalSeconds, 1), Math.Round(seen.Ends.TotalSeconds, 1), seen.ShowsSponsors)));
        (LogLevel level, string line, _) = Assert.Single(harness.Log.Lines);
        Assert.Equal(LogLevel.Information, level);
        Assert.Contains("2 place(s), 2 of them now, 1 showing them", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-037: once the letters were seen the recording is detected again with the place in its programme, and neither looked at nor detected a third time")]
    public async Task TheLettersMakeTheDetectionAgain()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Reader.Answer = (asked, _) => Task.FromResult(SponsorLettersRead.Read(asked.From > Between));
        double before = harness.Detection.Detections.Of(id)!.CmShare;

        await harness.Job().LookAsync(Cancel);
        RecordingDetection? again = await harness.DetectAsync(2);

        Assert.Equal(id, again?.RecordingId);
        Assert.Equal(before / 2, again!.CmShare, 3);
        Assert.Null(await harness.DetectAsync(3));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 0, true), await harness.Job().LookAsync(Cancel));
        Assert.Null(await harness.DetectAsync(4));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await harness.Job().LookAsync(Cancel));
        Assert.Equal(BothPlaces, harness.Read);
    }

    [Fact(DisplayName = "BR-CD-037: a recording in which no letters were seen is kept as looked at, and is not detected again")]
    public async Task NoLettersChangeNothing()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Reader.Answer = (_, _) => Task.FromResult(SponsorLettersRead.Read(false));

        await harness.Job().LookAsync(Cancel);

        Assert.Equal([false, false], harness.Detection.Sightings.All().Select(seen => seen.ShowsSponsors));
        Assert.Null(harness.Detection.Sightings.FinishedOf(id)!.LettersAt);
        Assert.Null(await harness.DetectAsync(2));
    }

    [Theory(DisplayName = "BR-CD-037: nothing is looked at while a recording or a viewing goes on or a reservation is near")]
    [InlineData(true, false, false, SpareTimeVerdict.Recording)]
    [InlineData(false, true, false, SpareTimeVerdict.Watching)]
    [InlineData(false, false, true, SpareTimeVerdict.ReservationSoon)]
    public async Task NothingIsLookedAtWhileBusy(bool recording, bool watching, bool reservation, SpareTimeVerdict verdict)
    {
        using SponsorLettersHarness harness = new();
        await harness.DetectedAsync(0);
        Busy(harness, recording, watching, reservation);

        Assert.Equal(new SponsorLettersLook(verdict), await harness.Job().LookAsync(Cancel));
        Assert.Empty(harness.Reader.Asked);
    }

    [Theory(DisplayName = "BR-CD-037: a place being looked at is dropped when a recording or a viewing begins, what was seen before stays, and later only the rest is looked at")]
    [InlineData(true, SpareTimeVerdict.Recording)]
    [InlineData(false, SpareTimeVerdict.Watching)]
    public async Task APlaceIsDroppedWhenSomethingBegins(bool recording, SpareTimeVerdict verdict)
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Reader.Answer = async (asked, token) =>
        {
            if (asked.From > Between)
            {
                Busy(harness, recording, !recording, false);
                await Task.Delay(Timeout.Infinite, token);
            }

            return SponsorLettersRead.Read(true);
        };

        SponsorLettersLook dropped = await harness.Job().LookAsync(Cancel);

        Assert.Equal((new SponsorLettersLook(verdict, null, 1), 1), (dropped, harness.Reader.Stopped));
        Assert.Single(harness.Detection.Sightings.All());
        Assert.Null(harness.Detection.Sightings.FinishedOf(id));

        Busy(harness, false, false, false);
        harness.Reader.Answer = (_, _) => Task.FromResult(SponsorLettersRead.Read(false));

        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 1, true), await harness.Job().LookAsync(Cancel));
        Assert.Equal([.. BothPlaces, BothPlaces[1]], harness.Read);
        Assert.NotNull(harness.Detection.Sightings.FinishedOf(id)!.LettersAt);
    }

    [Fact(DisplayName = "BR-CD-037: the newest recording is looked at first, and one whose file is gone is not")]
    public async Task TheNewestWithAFileIsLookedAtFirst()
    {
        using SponsorLettersHarness harness = new() { Settings = new SponsorLettersSettings { AtMostALook = 1, WhileReading = TimeSpan.FromMilliseconds(5) } };
        RecordingId older = await harness.DetectedAsync(9);
        RecordingId newer = await harness.DetectedAsync(2);
        await harness.DetectedAsync(1, withAFile: false);
        SponsorLettersJob job = harness.Job();

        Assert.Equal(
            [newer, older, null],
            new[] { (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording });
    }

    [Fact(DisplayName = "a recording under a root this process does not mount is not looked at, though a file of its name is there, and the next one is")]
    public async Task ARecordingUnderARootNotMountedIsNotLookedAt()
    {
        using SponsorLettersHarness harness = new() { Settings = new SponsorLettersSettings { AtMostALook = 1, WhileReading = TimeSpan.FromMilliseconds(5) } };
        RecordingId mounted = await harness.DetectedAsync(9);
        await harness.DetectedAsync(2, under: WordsHearingHarness.Unmounted);
        SponsorLettersJob job = harness.Job();

        Assert.Equal(
            [mounted, null],
            new[] { (await job.LookAsync(Cancel)).Recording, (await job.LookAsync(Cancel)).Recording });
    }

    [Fact(DisplayName = "BR-CD-037: a place that could not be read is passed by, the others are looked at, and one line tells how many failed and why the first did")]
    public async Task AFailedPlaceDoesNotKeepTheOthersFromBeingLookedAt()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Reader.Answer = (asked, _) => asked.From < Between ? throw new IOException("no room is left") : Task.FromResult(SponsorLettersRead.Read(true));
        SponsorLettersJob job = harness.Job();

        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 1, true), await job.LookAsync(Cancel));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        Assert.Equal(BothPlaces, harness.Read);
        Assert.Equal(1, harness.Detection.Sightings.FinishedOf(id)!.FailedPlaces);
        Assert.Equal(id, (await harness.DetectAsync(2))?.RecordingId);
        (LogLevel level, string line, Exception? cause) = Assert.Single(harness.Log.Lines);
        Assert.Equal((LogLevel.Error, typeof(IOException)), (level, cause?.GetType()));
        Assert.Contains("1 of 2 place(s)", line, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "BR-CD-037: once the app has started again only the place that failed is looked at once more, and no more after that")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedPlaceIsTriedOnceMoreAfterTheAppStartsAgain(bool readThen)
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        harness.Reader.Answer = (asked, _) => Task.FromResult(asked.From < Between ? SponsorLettersRead.Failed("ffmpeg exited 3") : SponsorLettersRead.Read(false));
        await harness.Job().LookAsync(Cancel);

        Assert.Equal(LogLevel.Warning, Assert.Single(harness.Log.Lines).Level);

        if (readThen)
        {
            harness.Reader.Answer = (_, _) => Task.FromResult(SponsorLettersRead.Read(true));
        }

        SponsorLettersJob again = harness.Job();

        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, readThen ? 1 : 0, true), await again.LookAsync(Cancel));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await again.LookAsync(Cancel));
        Assert.Equal([.. BothPlaces, BothPlaces[0]], harness.Read);
        Assert.Equal(readThen ? 0 : 1, harness.Detection.Sightings.FinishedOf(id)!.FailedPlaces);
    }

    [Fact(DisplayName = "BR-CD-037: what an earlier reader saw is looked at again by the one in use")]
    public async Task WhatAnotherReaderSawIsLookedAtAgain()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        PlaceToSee place = new(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(115));
        await harness.Detection.Sightings.KeepAsync(SponsorSighting.Of(id, place, SponsorLetters.Version + 1, true, SegmentDetectionHarness.Now), Cancel);
        harness.Reader.Answer = (_, _) => Task.FromResult(SponsorLettersRead.Read(false));

        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 2, true), await harness.Job().LookAsync(Cancel));
        Assert.NotNull(harness.Detection.Sightings.FinishedOf(id)!.LettersAt);
    }

    [Fact(DisplayName = "BR-CD-037: learning data that cannot be read passes the recording over with what failed until the app starts again")]
    public async Task LearningDataThatCannotBeReadPassesTheRecordingOver()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(1);
        harness.Detection.Worklist.Unreadable.Add(id);
        SponsorLettersJob job = harness.Job();

        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id), await job.LookAsync(Cancel));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await job.LookAsync(Cancel));
        Assert.Equal([id], job.PassedOver);
        (LogLevel level, _, Exception? cause) = Assert.Single(harness.Log.Lines);
        Assert.Equal((LogLevel.Error, typeof(InvalidDataException)), (level, cause?.GetType()));
    }

    [Fact(DisplayName = "BR-CD-037: the job looks at what waits by itself, and stopping the app drops the place being looked at")]
    public async Task TheJobRunsByItself()
    {
        using SponsorLettersHarness harness = new();
        RecordingId id = await harness.DetectedAsync(0);
        TaskCompletionSource second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Reader.Answer = async (asked, token) =>
        {
            if (asked.From > Between)
            {
                second.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }

            return SponsorLettersRead.Read(true);
        };
        SponsorLettersJob job = harness.Job();

        await job.StartAsync(Cancel);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await job.StopAsync(Cancel);

        Assert.Equal((1, 1), (harness.Reader.Stopped, harness.Detection.Sightings.All().Count));
        Assert.Null(harness.Detection.Sightings.FinishedOf(id));
        Assert.Empty(job.PassedOver);
    }

    private static void Busy(SponsorLettersHarness harness, bool recording, bool watching, bool reservation)
    {
        harness.Detection.Recording = recording;
        harness.Detection.Watching = watching;
        harness.Detection.NextReservationStartsAt = reservation ? SegmentDetectionHarness.Now.AddMinutes(5) : null;
    }
}

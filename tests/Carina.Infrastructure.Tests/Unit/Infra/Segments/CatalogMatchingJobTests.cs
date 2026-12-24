using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using static Carina.Infrastructure.Tests.Unit.Infra.Segments.CatalogMatchingHarness;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class CatalogMatchingJobTests
{
    private const int Advert = 938;

    [Fact(DisplayName = "BR-CD-004: nothing is matched while something is being recorded")]
    public async Task NothingIsMatchedWhileRecording()
    {
        using CatalogMatchingHarness harness = new();
        await harness.ReadAsync(Sound(1), 0, "架空の物語");
        harness.Recording = true;

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Equal(SpareTimeVerdict.Recording, look.Verdict);
        Assert.Null(look.Matched);
        Assert.Empty(harness.Worklist.Heard);
    }

    [Fact(DisplayName = "a recording read to its end is matched against a recent one, the shared piece starting an entry with a stretch in each")]
    public async Task ARecordingIsMatchedAgainstARecentOne()
    {
        using CatalogMatchingHarness harness = new();
        uint[] earlier = Sound(1);
        RecordingId before = await harness.ReadAsync(earlier, 7, "架空のクイズ");
        RecordingId heard = await harness.ReadAsync(Sharing(Sound(2), earlier, 5_000, 9_000, Advert), 0, "架空の物語");

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Equal(heard, look.Matched?.Recording);
        Assert.True(look.Marked);
        CatalogEntry entry = Assert.Single(harness.Catalog.Entries);
        Assert.Equal(CatalogKind.Cm, entry.Kind);
        Assert.Equal(0.9, entry.Confidence);
        Assert.Equal([before, heard], harness.Catalog.Occurrences.Select(occurrence => occurrence.RecordingId).OrderBy(id => id.Equals(heard)));
        Assert.False(harness.Records.Row(heard)!.AwaitsMatching);
        Assert.Equal(Now, harness.Records.Row(heard)!.MatchedAt);
    }

    [Fact(DisplayName = "one recording is matched a look, the most recently started first, and a look with none waiting matches nothing")]
    public async Task OneRecordingIsMatchedALook()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId older = await harness.ReadAsync(Sound(1), 3, "架空のクイズ");
        RecordingId newer = await harness.ReadAsync(Sound(2), 1, "架空の物語");
        CatalogMatchingJob job = harness.Job();

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook third = await job.LookAsync(CancellationToken.None);

        Assert.Equal(newer, first.Matched?.Recording);
        Assert.Equal(older, second.Matched?.Recording);
        Assert.Equal(SpareTimeVerdict.Spare, third.Verdict);
        Assert.Null(third.Matched);
        Assert.Equal(2, harness.Catalog.Keeps);
    }

    [Fact(DisplayName = "a recording that cannot be matched is set aside for an hour with a warning naming it, its failures and when it is tried again, and the recording behind it is matched at the next look")]
    public async Task ARecordingThatCannotBeMatchedIsSetAsideAndTheOneBehindItIsMatched()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId behind = await harness.ReadAsync(Sound(1), 90, "架空のクイズ");
        RecordingId stuck = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        InvalidOperationException thrown = new("its sound could not be heard");
        HeardOf<CatalogMatchingJob> heard = new();
        CatalogMatchingJob job = harness.Job(heard: heard);
        harness.Worklist.WhileHearing = recording => Refuse(recording, stuck, thrown);

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook third = await job.LookAsync(CancellationToken.None);

        Assert.Equal((SpareTimeVerdict.Spare, null, false), (first.Verdict, first.Matched, first.Marked));
        Assert.Equal(behind, second.Matched?.Recording);
        Assert.Null(third.Matched);
        HeardLine line = Assert.Single(heard.Saying("could not be matched"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Same(thrown, line.Thrown);
        Assert.Equal(stuck.Wire, line.Value("Recording"));
        Assert.Equal(1, line.Value("Failures"));
        Assert.Equal(Now.AddHours(1), line.Value("RetryAt"));
        Assert.Contains("set aside", line.Text, StringComparison.Ordinal);
        LearningExtraction setAside = harness.Records.Row(stuck)!;
        Assert.Equal((1, (DateTime?)Now, (DateTime?)Now.AddHours(1), true), (setAside.MatchingFailures, setAside.MatchingFailedAt, setAside.MatchingRetryAt, setAside.AwaitsMatching));
        Assert.False(harness.Records.Row(behind)!.AwaitsMatching);
    }

    [Fact(DisplayName = "a recording set aside is tried again once its time comes, each further failure said at debug while it fails the same way, and the fourth failure gives it up with a warning, after which it is not tried again")]
    public async Task ARecordingSetAsideIsTriedAgainAndGivenUpAtTheFourthFailure()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId stuck = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Worklist.WhileHearing = _ => throw new InvalidOperationException("its sound could not be heard");
        List<int> heardAt = [];

        foreach (DateTime at in new[] { Now, Now.AddMinutes(59), Now.AddHours(1), Now.AddHours(3), Now.AddHours(7), Now.AddYears(1) })
        {
            int before = harness.Worklist.Heard.Count;
            await harness.Job(at: at, heard: heard).LookAsync(CancellationToken.None);
            heardAt.Add(harness.Worklist.Heard.Count - before);
        }

        IReadOnlyList<HeardLine> told = heard.Saying("could not be matched");
        Assert.Equal([1, 0, 1, 1, 1, 0], heardAt);
        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Debug, LogLevel.Warning], told.Select(line => line.Level));
        Assert.Equal([1, 2, 3, 4], told.Select(line => (int)line.Value("Failures")!));
        Assert.Contains("given up", told[3].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(told[3].Values, value => value.Key == "RetryAt");
        Assert.IsType<InvalidOperationException>(told[3].Thrown);
        Assert.Equal(stuck.Wire, told[3].Value("Recording"));
        Assert.True(harness.Records.Row(stuck)!.MatchingGivenUp);
        Assert.Equal(0, harness.Lately.Held);
    }

    [Fact(DisplayName = "a recording that goes on failing to be matched for another reason is a warning again, with what was thrown that time")]
    public async Task ARecordingThatCannotBeMatchedForAnotherReasonIsAWarningAgain()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId stuck = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        HeardOf<CatalogMatchingJob> heard = new();
        TimeoutException away = new("the ledger did not answer");

        harness.Worklist.WhileHearing = _ => throw new InvalidOperationException("its sound could not be heard");
        await harness.Job(heard: heard).LookAsync(CancellationToken.None);
        harness.Worklist.WhileHearing = _ => throw away;
        await harness.Job(at: Now.AddHours(1), heard: heard).LookAsync(CancellationToken.None);
        await harness.Job(at: Now.AddHours(3), heard: heard).LookAsync(CancellationToken.None);

        IReadOnlyList<HeardLine> told = heard.Saying("could not be matched");
        Assert.Equal([LogLevel.Warning, LogLevel.Warning, LogLevel.Debug], told.Select(line => line.Level));
        Assert.Same(away, told[1].Thrown);
        Assert.Equal(stuck.Wire, told[1].Value("Recording"));
        Assert.Equal(2, told[1].Value("Failures"));
    }

    [Fact(DisplayName = "a recording followed to its end that cannot be matched is set aside the same way and is not told on to be detected, and once it is matched nothing about its failure is remembered")]
    public async Task AFollowedRecordingThatCannotBeMatchedIsSetAsideTheSameWay()
    {
        using CatalogMatchingHarness harness = new();
        await harness.ReadAsync(Sound(1), 7, "架空のクイズ");
        RecordingId stuck = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Worklist.WhileHearing = _ => throw new InvalidOperationException("its sound could not be heard");

        CatalogMatchingLook atOnce = await harness.Job(heard: heard).MatchFollowedAsync(stuck, CancellationToken.None);
        bool toldOn = harness.MatchedAtOnce.TryTake(out _);
        harness.Worklist.WhileHearing = null;
        CatalogMatchingLook later = await harness.Job(at: Now.AddHours(1), heard: heard).LookAsync(CancellationToken.None);

        Assert.Null(atOnce.Matched);
        Assert.False(toldOn);
        HeardLine line = Assert.Single(heard.Saying("could not be matched"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(stuck.Wire, line.Value("Recording"));
        Assert.Equal(1, line.Value("Failures"));
        Assert.Equal(stuck, later.Matched?.Recording);
        Assert.Equal(0, harness.Records.Row(stuck)!.MatchingFailures);
        Assert.Equal(0, harness.Lately.Held);
    }

    [Fact(DisplayName = "a recording whose failure to be matched cannot be written to its record is an error carrying what was thrown, the look throws what the record did, and the recording stays first in line")]
    public async Task ARecordingWhoseFailureCannotBeWrittenStaysFirstInLine()
    {
        using CatalogMatchingHarness harness = new();
        await harness.ReadAsync(Sound(1), 90, "架空のクイズ");
        RecordingId stuck = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        InvalidOperationException thrown = new("its sound could not be heard");
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Worklist.WhileHearing = recording => Refuse(recording, stuck, thrown);
        harness.Records.FailsSaving = recording => recording.Equals(stuck);

        InvalidOperationException written = await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Job(heard: heard).LookAsync(CancellationToken.None));

        Assert.NotSame(thrown, written);
        HeardLine line = Assert.Single(heard.Saying("could not be matched"));
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Equal(stuck.Wire, line.Value("Recording"));
        Assert.Same(thrown, line.Thrown);
        Assert.Contains("could not be written", line.Text, StringComparison.Ordinal);
        Assert.Equal(0, harness.Records.Row(stuck)!.MatchingFailures);
        Assert.Equal(stuck, (await harness.Worklist.NextAsync(Now, CancellationToken.None))?.RecordingId);
    }

    [Fact(DisplayName = "a recording that cannot be matched while its record changes counts no failure, says so, and is matched as it now stands at the next look")]
    public async Task ARecordingWhoseRecordChangedMeanwhileCountsNoFailure()
    {
        using CatalogMatchingHarness harness = new();
        await harness.ReadAsync(Sound(1), 90, "架空のクイズ");
        RecordingId stuck = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        HeardOf<CatalogMatchingJob> heard = new();
        CatalogMatchingJob job = harness.Job(heard: heard);
        harness.Worklist.WhileHearing = recording =>
        {
            Reread(harness, recording, stuck);
            Refuse(recording, stuck, new InvalidOperationException("its sound could not be heard"));
        };

        await job.LookAsync(CancellationToken.None);
        harness.Worklist.WhileHearing = null;
        CatalogMatchingLook again = await job.LookAsync(CancellationToken.None);

        HeardLine line = Assert.Single(heard.Saying("could not be matched"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(stuck.Wire, line.Value("Recording"));
        Assert.Equal(ExtractionChange.Declined, line.Value("Change"));
        Assert.Contains("changed meanwhile", line.Text, StringComparison.Ordinal);
        Assert.Equal(stuck, again.Matched?.Recording);
    }

    [Fact(DisplayName = "the shared piece found once is not found again when the other recording is matched, and a later recording joins its entry")]
    public async Task APieceFoundOnceIsNotFoundAgain()
    {
        using CatalogMatchingHarness harness = new();
        uint[] source = Sound(1);
        await harness.ReadAsync(Sharing(Sound(3), source, 1_000, 9_000, Advert), 14, "架空のクイズ");
        await harness.ReadAsync(Sharing(Sound(2), source, 5_000, 9_000, Advert), 7, "架空の物語");
        CatalogMatchingJob job = harness.Job();

        await job.LookAsync(CancellationToken.None);
        await job.LookAsync(CancellationToken.None);
        RecordingId later = await harness.ReadAsync(Sharing(Sound(4), source, 12_000, 9_000, Advert), 0, "架空の天気", updatedMinutesAgo: 1);
        CatalogMatchingLook look = await job.LookAsync(CancellationToken.None);

        CatalogEntry entry = Assert.Single(harness.Catalog.Entries);
        Assert.Equal(later, look.Matched?.Recording);
        Assert.Equal(3, harness.Catalog.Occurrences.Count);
        Assert.Contains(harness.Catalog.Occurrences, occurrence => occurrence.RecordingId.Equals(later) && occurrence.EntryId.Equals(entry.Id));
    }

    [Fact(DisplayName = "a recording started more than sixty days apart is not matched against")]
    public async Task ARecordingFarApartIsNotMatchedAgainst()
    {
        using CatalogMatchingHarness harness = new();
        uint[] earlier = Sound(1);
        RecordingId longAgo = await harness.ReadAsync(earlier, 61, "架空のクイズ");
        LearningExtraction kept = harness.Records.Row(longAgo)!;
        kept.Matched(Now);
        harness.Records.Hold(kept);
        await harness.ReadAsync(Sharing(Sound(2), earlier, 5_000, 9_000, Advert), 0, "架空の物語");

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.NotNull(look.Matched);
        Assert.DoesNotContain(longAgo, harness.Worklist.Heard);
        Assert.Empty(harness.Catalog.Entries);
    }

    [Fact(DisplayName = "a record that changed while it was matched keeps waiting, and is matched again without adding a stretch twice")]
    public async Task ARecordThatChangedMeanwhileKeepsWaiting()
    {
        using CatalogMatchingHarness harness = new();
        uint[] earlier = Sound(1);
        await harness.ReadAsync(earlier, 7, "架空のクイズ");
        RecordingId heard = await harness.ReadAsync(Sharing(Sound(2), earlier, 5_000, 9_000, Advert), 0, "架空の物語");
        CatalogMatchingJob job = harness.Job();
        harness.Worklist.WhileHearing = recording => Reread(harness, recording, heard);

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        harness.Worklist.WhileHearing = null;
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);

        Assert.False(first.Marked);
        Assert.True(second.Marked);
        Assert.Equal(heard, second.Matched?.Recording);
        Assert.Single(harness.Catalog.Entries);
        Assert.Equal(2, harness.Catalog.Occurrences.Count);
    }

    [Fact(DisplayName = "a recording followed to its end is matched at once, even while something is being recorded, and the rest wait for spare time")]
    public async Task ARecordingFollowedToItsEndIsMatchedAtOnce()
    {
        using CatalogMatchingHarness harness = new();
        uint[] earlier = Sound(1);
        RecordingId waiting = await harness.ReadAsync(earlier, 7, "架空のクイズ");
        RecordingId followed = await harness.ReadAsync(Sharing(Sound(2), earlier, 5_000, 9_000, Advert), 0, "架空の物語");
        harness.Recording = true;
        CatalogMatchingJob job = harness.Job();

        CatalogMatchingLook atOnce = await job.MatchFollowedAsync(followed, CancellationToken.None);
        CatalogMatchingLook inSpareTime = await job.LookAsync(CancellationToken.None);

        Assert.Null(atOnce.Verdict);
        Assert.Equal(followed, atOnce.Matched?.Recording);
        Assert.True(atOnce.Marked);
        Assert.Single(harness.Catalog.Entries);
        Assert.Equal(SpareTimeVerdict.Recording, inSpareTime.Verdict);
        Assert.Null(inSpareTime.Matched);
        Assert.True(harness.Records.Row(waiting)!.AwaitsMatching);
    }

    [Fact(DisplayName = "BR-CD-004: a recording followed to its end and marked as matched at once is told on to be detected at once, and one matched in spare time is not")]
    public async Task ARecordingMatchedAtOnceIsToldOnToBeDetected()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId waiting = await harness.ReadAsync(Sound(1), 7, "架空のクイズ");
        RecordingId followed = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        CatalogMatchingJob job = harness.Job();

        await job.MatchFollowedAsync(followed, CancellationToken.None);
        bool toldOnce = harness.MatchedAtOnce.TryTake(out RecordingId? told);
        CatalogMatchingLook inSpareTime = await job.LookAsync(CancellationToken.None);

        Assert.True(toldOnce);
        Assert.Equal(followed, told);
        Assert.Equal(waiting, inSpareTime.Matched?.Recording);
        Assert.False(harness.MatchedAtOnce.TryTake(out _));
    }

    [Fact(DisplayName = "a recording followed to its end whose data was not read to the end, or that is already matched, is not matched at once nor told on to be detected")]
    public async Task OnlyARecordReadToTheEndAndWaitingIsMatchedAtOnce()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId cutShort = await harness.ReadAsync(Sound(1), 0, "架空の物語");
        RecordingId matched = await harness.ReadAsync(Sound(2), 1, "架空のクイズ");
        LearningExtraction partway = harness.Records.Row(cutShort)!;
        LearningExtraction done = harness.Records.Row(matched)!;
        partway.Outdate(new ExtractionVersion(LearningData.ExtractionVersion + 1, ExtractionOrigin.RecordingFile), Now);
        partway.Read(new ExtractionVersion(LearningData.ExtractionVersion + 1, ExtractionOrigin.RecordingFile), Now);
        partway.FinishPartway(Now);
        done.Matched(Now);
        harness.Records.Hold(partway);
        harness.Records.Hold(done);
        CatalogMatchingJob job = harness.Job();

        CatalogMatchingLook partial = await job.MatchFollowedAsync(cutShort, CancellationToken.None);
        CatalogMatchingLook again = await job.MatchFollowedAsync(matched, CancellationToken.None);

        Assert.Equal(new CatalogMatchingLook(null, null, false), partial);
        Assert.Equal(new CatalogMatchingLook(null, null, false), again);
        Assert.Empty(harness.Worklist.Heard);
        Assert.True(harness.Records.Row(cutShort)!.AwaitsMatching);
        Assert.False(harness.MatchedAtOnce.TryTake(out _));
    }

    [Fact(DisplayName = "the running job takes a recording followed to its end as soon as it is told, without waiting for its next look")]
    public async Task TheRunningJobTakesAFollowedRecordingAsSoonAsItIsTold()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId waiting = await harness.ReadAsync(Sound(1), 7, "架空のクイズ");
        RecordingId followed = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        harness.Recording = true;
        CatalogMatchingJob job = harness.Job(new CatalogMatchingSettings { BeforeFirstLook = TimeSpan.FromHours(1), BetweenLooks = TimeSpan.FromHours(1) });

        await job.StartAsync(CancellationToken.None);
        harness.Followed.Tell(followed);
        await Eventually.Happens(() => harness.Records.Row(followed)?.AwaitsMatching is false, "the recording told was never matched");
        await job.StopAsync(CancellationToken.None);

        Assert.True(harness.Records.Row(waiting)!.AwaitsMatching);
        Assert.Equal(followed, harness.Worklist.Heard[0]);
    }

    [Fact(DisplayName = "the running job matches the recordings waiting for spare time on its own looks, the next soon after a match")]
    public async Task TheRunningJobMatchesTheWaitingRecordingsOnItsOwnLooks()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId older = await harness.ReadAsync(Sound(1), 3, "架空のクイズ");
        RecordingId newer = await harness.ReadAsync(Sound(2), 1, "架空の物語");
        CatalogMatchingJob job = harness.Job(new CatalogMatchingSettings
        {
            BeforeFirstLook = TimeSpan.FromMilliseconds(10),
            BetweenLooks = TimeSpan.FromHours(1),
            AfterAMatch = TimeSpan.FromMilliseconds(10),
        });

        await job.StartAsync(CancellationToken.None);
        await Eventually.Happens(
            () => harness.Records.Row(older)?.AwaitsMatching is false && harness.Records.Row(newer)?.AwaitsMatching is false,
            "the recordings waiting for spare time were never both matched");
        await job.StopAsync(CancellationToken.None);

        Assert.Equal(newer, harness.Worklist.Heard[0]);
    }

    [Fact(DisplayName = "the counting of a match runs on the lowest priority scheduler: making the matcher, the entries, each other recording, the recording itself and the catalog change")]
    public async Task TheCountingOfAMatchRunsOnTheLowestPriorityScheduler()
    {
        using CatalogMatchingHarness harness = new();
        uint[] earlier = Sound(1);
        await harness.ReadAsync(earlier, 7, "架空のクイズ");
        RecordingId heard = await harness.ReadAsync(Sharing(Sound(2), earlier, 5_000, 9_000, Advert), 0, "架空の物語");

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Equal(heard, look.Matched?.Recording);
        Assert.Equal(5, harness.Lowest.Ran);
    }

    [Fact(DisplayName = "the counting runs on a thread of its own at the lowest priority, and on Linux at the highest nice value")]
    public async Task TheCountingRunsAtTheLowestPriority()
    {
        using LowestPriorityScheduler lowest = new();

        (int Thread, ThreadPriority Priority, string? Nice) seen = await lowest.Run(
            () => (Environment.CurrentManagedThreadId, Thread.CurrentThread.Priority, NiceOfThisThread()),
            CancellationToken.None);

        Assert.NotEqual(Environment.CurrentManagedThreadId, seen.Thread);
        Assert.Equal(1, lowest.Ran);
        Assert.Equal(ThreadPriority.Lowest, seen.Priority);
        Assert.Equal(OperatingSystem.IsLinux() ? LowestPriorityScheduler.LowestNice : null, (await lowest.Lowered).Nice);
        Assert.Equal(OperatingSystem.IsLinux() ? "19" : null, seen.Nice);
    }

    [Fact(DisplayName = "BR-CD-005: in spare time with no recording waiting, an entry estimated before the rows for openings and endings is estimated again, once")]
    public async Task AnEntryEstimatedBeforeTheThemesIsEstimatedAgainOnce()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        CatalogMatchingJob job = harness.Job();

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);

        Assert.Same(entry, first.Reestimated);
        Assert.Null(first.Matched);
        Assert.Equal((CatalogKind.Opening, 0.8, CatalogDecision.Pattern), (entry.Kind, entry.Confidence, entry.DecidedBy));
        Assert.Equal(CatalogKinds.Version, entry.KindsVersion);
        Assert.Equal(Now, entry.UpdatedAt);
        Assert.Equal(new CatalogMatchingLook(SpareTimeVerdict.Spare, null, false), second);
        Assert.Equal(1, harness.Catalog.Keeps);
    }

    [Fact(DisplayName = "BR-CD-005: an entry of one series estimated again in spare time is read beside the stretches heard in its recordings, and carries on the opening it follows")]
    public async Task AnEntryEstimatedAgainCarriesOnTheOpeningItFollows()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId[] weeks = [await harness.ReadAsync(Sound(12), 14, "架空の物語"), await harness.ReadAsync(Sound(11), 7, "架空の物語")];

        foreach (RecordingId week in weeks)
        {
            LearningExtraction record = harness.Records.Row(week)!;
            record.Matched(Now);
            harness.Records.Hold(record);
        }

        CatalogEntry head = Kept(harness, weeks, CatalogKind.Opening, 0.8, Into, Heard, CatalogKinds.Version);
        CatalogEntry phrase = Kept(harness, weeks, CatalogKind.ProgrammeFixture, 0.7, Into + Heard, TimeSpan.FromSeconds(13), CatalogKinds.FirstVersion);

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Same(phrase, look.Reestimated);
        Assert.Equal((CatalogKind.Opening, 0.8, CatalogDecision.Continuation), (phrase.Kind, phrase.Confidence, phrase.DecidedBy));
        Assert.Equal((CatalogKind.Opening, CatalogDecision.Pattern), (head.Kind, head.DecidedBy));
    }

    [Fact(DisplayName = "BR-CD-005: a sponsor's advert kept as a programme fixture by an earlier version is estimated again in spare time beside the advert of its break, as an advert of one series, and every recording that hears it is detected again")]
    public async Task ASponsorsAdvertIsEstimatedAgainAsAnAdvert()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId[] weeks = [await harness.ReadAsync(Sound(12), 14, "架空の深夜番組"), await harness.ReadAsync(Sound(11), 7, "架空の深夜番組")];
        RecordingId quiz = await harness.ReadAsync(Sound(13), 3, "架空のクイズ");

        foreach (RecordingId recording in weeks.Append(quiz))
        {
            LearningExtraction record = harness.Records.Row(recording)!;
            record.Matched(Now.AddHours(-1));
            harness.Records.Hold(record);
        }

        Dictionary<RecordingId, RecordingDetection> detected = weeks.ToDictionary(week => week, Detected);
        TimeSpan slot = TimeSpan.FromSeconds(14);
        Kept(harness, [weeks[0], quiz], CatalogKind.Cm, 0.9, Into + TimeSpan.FromSeconds(15), slot, CatalogKinds.Version);
        CatalogEntry sponsor = Kept(harness, weeks, CatalogKind.ProgrammeFixture, 0.7, Into, slot, CatalogKinds.Version - 1);
        bool awaitedBefore = weeks.Any(week => RecordingDetection.IsAwaited(harness.Records.Row(week)!, detected[week], SegmentModelVersion.FirstNumber));

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Same(sponsor, look.Reestimated);
        Assert.Equal((CatalogKind.Cm, 0.5, CatalogDecision.Pattern), (sponsor.Kind, sponsor.Confidence, sponsor.DecidedBy));
        Assert.False(awaitedBefore);
        Assert.All(weeks, week => Assert.Equal(
            ((DateTime?)Now, true),
            (harness.Records.Row(week)!.MatchedAt, RecordingDetection.IsAwaited(harness.Records.Row(week)!, detected[week], SegmentModelVersion.FirstNumber))));
    }

    [Theory(DisplayName = "BR-CD-004: an entry estimated again as another kind has every recording that hears it taken as matched again, so that it is detected again, and one estimated again as the kind and confidence it had has none")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEntryRecastHasItsRecordingsDetectedAgain(bool asItWas)
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness, asTheOpening: asItWas, matched: Now.AddHours(-1));
        RecordingId[] hearing = [.. harness.Catalog.Occurrences.Select(occurrence => occurrence.RecordingId)];
        Dictionary<RecordingId, RecordingDetection> detected = hearing.ToDictionary(recording => recording, Detected);

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Same(entry, look.Reestimated);
        Assert.Equal((CatalogKind.Opening, 0.8), (entry.Kind, entry.Confidence));
        Assert.All(hearing, recording => Assert.Equal(
            (asItWas ? Now.AddMinutes(-10) : Now, !asItWas),
            (harness.Records.Row(recording)!.MatchedAt, RecordingDetection.IsAwaited(harness.Records.Row(recording)!, detected[recording], SegmentModelVersion.FirstNumber))));
    }

    [Fact(DisplayName = "BR-CD-004: a match that starts an advert heard in a recording matched before has that recording taken as matched again, and a later recording joining the advert as it was has none taken again")]
    public async Task AMatchStartingAnAdvertHasTheOtherRecordingDetectedAgain()
    {
        using CatalogMatchingHarness harness = new();
        uint[] source = Sound(1);
        RecordingId before = await harness.ReadAsync(Sharing(Sound(3), source, 1_000, 9_000, Advert), 13, "架空のクイズ");
        LearningExtraction earlier = harness.Records.Row(before)!;
        earlier.Matched(Now.AddHours(-1));
        harness.Records.Hold(earlier);
        RecordingId heard = await harness.ReadAsync(Sharing(Sound(2), source, 5_000, 9_000, Advert), 8, "架空の物語");

        await harness.Job().LookAsync(CancellationToken.None);
        DateTime? beforeMatched = harness.Records.Row(before)!.MatchedAt;
        DateTime? heardMatched = harness.Records.Row(heard)!.MatchedAt;
        RecordingId later = await harness.ReadAsync(Sharing(Sound(4), source, 12_000, 9_000, Advert), 0, "架空の天気", updatedMinutesAgo: 1);
        CatalogMatchingLook joined = await harness.Job(at: Now.AddMinutes(5)).LookAsync(CancellationToken.None);

        CatalogEntry advert = Assert.Single(harness.Catalog.Entries);
        Assert.Equal(later, joined.Matched?.Recording);
        Assert.Equal((CatalogKind.Cm, 0.9), (advert.Kind, advert.Confidence));
        Assert.Equal((Now, Now), (beforeMatched, heardMatched));
        Assert.Equal((Now, Now), (harness.Records.Row(before)!.MatchedAt, harness.Records.Row(heard)!.MatchedAt));
    }

    [Fact(DisplayName = "BR-CD-004, BR-CD-022: a match that hears the opening of the episode matched before has that episode taken as matched again")]
    public async Task AMatchStartingAnOpeningHasTheFirstEpisodeDetectedAgain()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId first = await harness.ReadAsync(Sharing(Sound(3), Sound(1), Opening, 0, Song), 7, "架空の物語");
        MatchedBefore(harness, first);
        RecordingId second = await harness.ReadAsync(Sharing(Sound(2), Sound(1), Opening, 0, Song), 0, "架空の物語");

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        CatalogEntry song = Assert.Single(harness.Catalog.Entries);
        Assert.Equal(second, look.Matched?.Recording);
        Assert.Equal((CatalogKind.Opening, 0.8), (song.Kind, song.Confidence));
        Assert.Equal(Now, harness.Records.Row(first)!.MatchedAt);
    }

    [Fact(DisplayName = "BR-CD-004: a match stopped before the episodes compared with the recording are taken as matched again leaves the recording waiting, and has them detected again once it is matched")]
    public async Task AMatchStoppedOnTheWayHasTheFirstEpisodeDetectedAgainLater()
    {
        using CatalogMatchingHarness harness = new();
        RecordingId first = await harness.ReadAsync(Sound(3), 7, "架空の物語");
        MatchedBefore(harness, first);
        RecordingId second = await harness.ReadAsync(Sound(2), 0, "架空の物語");
        DateTime later = Now.AddHours(1);
        harness.Records.FailsSaving = recording => recording.Equals(first);

        await harness.Job().LookAsync(CancellationToken.None);
        bool waits = harness.Records.Row(second)!.AwaitsMatching;
        harness.Records.FailsSaving = null;
        await harness.Job(at: later).LookAsync(CancellationToken.None);

        Assert.True(waits);
        Assert.False(harness.Records.Row(second)!.AwaitsMatching);
        Assert.Equal(later, harness.Records.Row(first)!.MatchedAt);
    }

    [Fact(DisplayName = "BR-CD-004: a match that finds an opening kept before in a recording matched before has that recording taken as matched again, and with it the episodes compared with the one matched, and none further away that was known to hold it")]
    public async Task AnOpeningFoundLaterInARecordingHasItDetectedAgain()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry kept = await OutdatedAsync(harness, CatalogKinds.Version, asTheOpening: true, matched: Before, weeks: 5);
        RecordingId[] knownToHoldIt = [.. harness.Catalog.Occurrences.Select(occurrence => occurrence.RecordingId)];
        RecordingId before = await harness.ReadAsync(Sharing(Sound(3), Sound(1), Opening, 0, Song), 3, "架空の物語");
        MatchedBefore(harness, before);
        await harness.ReadAsync(Sharing(Sound(2), Sound(1), Opening, 0, Song), 0, "架空の物語");

        await harness.Job().LookAsync(CancellationToken.None);

        Assert.Equal((CatalogKind.Opening, 0.8), (kept.Kind, kept.Confidence));
        Assert.Contains(harness.Catalog.Occurrences, occurrence => occurrence.EntryId.Equals(kept.Id) && occurrence.RecordingId.Equals(before));
        Assert.Equal(Now, harness.Records.Row(before)!.MatchedAt);
        Assert.Equal([Before, Before, Before, Before, Now], knownToHoldIt.Select(recording => harness.Records.Row(recording)!.MatchedAt));
    }

    [Fact(DisplayName = "an entry put back after a change of links is estimated again in spare time, once")]
    public async Task AnEntryPutBackIsEstimatedAgainOnce()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness, CatalogKinds.Unsettled);
        CatalogMatchingJob job = harness.Job();

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);

        Assert.Same(entry, first.Reestimated);
        Assert.Equal((CatalogKind.Opening, CatalogKinds.Version), (entry.Kind, entry.KindsVersion));
        Assert.Null(second.Reestimated);
        Assert.Equal(1, harness.Catalog.Keeps);
    }

    [Fact(DisplayName = "BR-CD-005: an entry that cannot be estimated again is set aside for an hour with a warning naming it, its failures and when it is tried again, and the entry behind it is estimated at the next look")]
    public async Task AnEntryThatCannotBeEstimatedAgainIsSetAsideAndTheOneBehindItIsEstimated()
    {
        using CatalogMatchingHarness harness = new();
        await OutdatedAsync(harness);
        await OutdatedAsync(harness);
        CatalogEntry[] waiting = [.. harness.Catalog.Entries.OrderBy(entry => entry.FirstSeenAt).ThenBy(entry => entry.Id.Value)];
        InvalidOperationException thrown = new("its stretches could not be read");
        HeardOf<CatalogMatchingJob> heard = new();
        CatalogMatchingJob job = harness.Job(heard: heard);
        harness.Catalog.WhileReading = entries => Refuse(entries, waiting[0].Id, thrown);

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook third = await job.LookAsync(CancellationToken.None);

        Assert.Equal(new CatalogMatchingLook(SpareTimeVerdict.Spare, null, false), first);
        Assert.Same(waiting[1], second.Reestimated);
        Assert.Null(third.Reestimated);
        HeardLine line = Assert.Single(heard.Saying("could not be estimated again"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Same(thrown, line.Thrown);
        Assert.Equal(waiting[0].Id.Value, line.Value("Entry"));
        Assert.Equal(1, line.Value("Failures"));
        Assert.Equal(Now.AddHours(1), line.Value("RetryAt"));
        Assert.Equal((1, (DateTime?)Now, (DateTime?)Now.AddHours(1)), (waiting[0].ReestimationFailures, waiting[0].ReestimationFailedAt, waiting[0].ReestimationRetryAt));
        Assert.True(waiting[0].AwaitsReestimation);
        Assert.Equal(1, harness.Catalog.Saves);
    }

    [Fact(DisplayName = "BR-CD-005: an entry set aside is estimated again once its time comes, each further failure said at debug while it fails the same way, and the fourth failure gives it up with a warning, after which it is not tried again")]
    public async Task AnEntrySetAsideIsTriedAgainAndGivenUpAtTheFourthFailure()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Catalog.WhileReading = _ => throw new InvalidOperationException("its stretches could not be read");
        List<bool> tried = [];

        foreach (DateTime at in new[] { Now, Now.AddMinutes(59), Now.AddHours(1), Now.AddHours(3), Now.AddHours(7), Now.AddYears(1) })
        {
            int before = heard.Saying("could not be estimated again").Count;
            await harness.Job(at: at, heard: heard).LookAsync(CancellationToken.None);
            tried.Add(heard.Saying("could not be estimated again").Count > before);
        }

        IReadOnlyList<HeardLine> told = heard.Saying("could not be estimated again");
        Assert.Equal([true, false, true, true, true, false], tried);
        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Debug, LogLevel.Warning], told.Select(line => line.Level));
        Assert.Equal([1, 2, 3, 4], told.Select(line => (int)line.Value("Failures")!));
        Assert.Contains("given up", told[3].Text, StringComparison.Ordinal);
        Assert.Equal(entry.Id.Value, told[3].Value("Entry"));
        Assert.True(entry.ReestimationGivenUp);
        Assert.Equal(0, harness.Lately.Held);
    }

    [Fact(DisplayName = "BR-CD-005: an entry whose failure to be estimated again cannot be written is an error carrying what was thrown, and the look throws what the catalog did")]
    public async Task AnEntryWhoseFailureCannotBeWrittenIsAnError()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        InvalidOperationException thrown = new("its stretches could not be read");
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Catalog.WhileReading = _ => throw thrown;
        harness.Catalog.WhileSaving = _ => throw new TimeoutException("the catalog did not answer");

        await Assert.ThrowsAsync<TimeoutException>(() => harness.Job(heard: heard).LookAsync(CancellationToken.None));

        HeardLine line = Assert.Single(heard.Saying("could not be estimated again"));
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Same(thrown, line.Thrown);
        Assert.Equal(entry.Id.Value, line.Value("Entry"));
        Assert.Contains("could not be written", line.Text, StringComparison.Ordinal);
        Assert.Equal(0, harness.Catalog.Saves);
    }

    [Fact(DisplayName = "BR-CD-005: an entry estimated again once it was set aside forgets its failures, and is not said to have failed again")]
    public async Task AnEntryEstimatedAgainAfterItWasSetAsideForgetsItsFailures()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Catalog.WhileReading = _ => throw new InvalidOperationException("its stretches could not be read");

        await harness.Job(heard: heard).LookAsync(CancellationToken.None);
        harness.Catalog.WhileReading = null;
        CatalogMatchingLook later = await harness.Job(at: Now.AddHours(1), heard: heard).LookAsync(CancellationToken.None);

        Assert.Same(entry, later.Reestimated);
        Assert.Equal((0, (DateTime?)null), (entry.ReestimationFailures, entry.ReestimationRetryAt));
        Assert.Single(heard.Saying("could not be estimated again"));
        Assert.Equal(0, harness.Lately.Held);
    }

    [Fact(DisplayName = "BR-CD-005: an entry a change of links puts back to wait while its estimation is failing has no failure counted against it, and the line says so")]
    public async Task AnEntryPutBackByAChangeOfLinksWhileFailingHasNoFailureCounted()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        HeardOf<CatalogMatchingJob> heard = new();
        harness.Catalog.WhileReading = _ => throw new InvalidOperationException("its stretches could not be read");
        await harness.Job(heard: heard).LookAsync(CancellationToken.None);
        CatalogEntry putBack = PutBackByAChangeOfLinks(entry);
        harness.Catalog.WhileReading = _ =>
        {
            harness.Catalog.Entries[harness.Catalog.Entries.IndexOf(entry)] = putBack;
            throw new InvalidOperationException("its stretches could not be read");
        };

        await harness.Job(at: Now.AddHours(1), heard: heard).LookAsync(CancellationToken.None);

        IReadOnlyList<HeardLine> told = heard.Saying("could not be estimated again");
        Assert.Equal(2, told.Count);
        Assert.Contains("no failure is counted", told[1].Text, StringComparison.Ordinal);
        Assert.Equal(entry.Id.Value, told[1].Value("Entry"));
        Assert.Equal((0, (DateTime?)null, (int?)null), (putBack.ReestimationFailures, putBack.ReestimationFailedAt, putBack.ReestimationFailedVersion));
        Assert.Equal(1, harness.Catalog.Saves);
    }

    [Fact(DisplayName = "BR-CD-005: an entry given up under an earlier version of the estimation is estimated again once the version is raised")]
    public async Task AnEntryGivenUpUnderAnEarlierVersionIsEstimatedAgain()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        CatalogEntry givenUpEarlier = GivenUpUnder(entry, CatalogKinds.Version - 1);
        harness.Catalog.Entries[harness.Catalog.Entries.IndexOf(entry)] = givenUpEarlier;

        CatalogMatchingLook look = await harness.Job().LookAsync(CancellationToken.None);

        Assert.Same(givenUpEarlier, look.Reestimated);
        Assert.Equal((CatalogKinds.Version, 0), (givenUpEarlier.KindsVersion, givenUpEarlier.ReestimationFailures));
    }

    private static CatalogEntry PutBackByAChangeOfLinks(CatalogEntry entry)
        => Copied(entry, CatalogKinds.Unsettled, 0, null, null);

    private static CatalogEntry GivenUpUnder(CatalogEntry entry, int version)
        => Copied(entry, entry.KindsVersion, CatalogRetry.MostRetries + 1, Now.AddDays(-1), version);

    private static CatalogEntry Copied(CatalogEntry entry, int kindsVersion, int failures, DateTime? failedAt, int? failedVersion)
        => CatalogEntry.Rehydrate(
            entry.Id,
            entry.Kind,
            entry.Confidence,
            entry.DecidedBy,
            entry.Length,
            entry.Fingerprint,
            entry.OccurrenceCount,
            entry.SeriesCount,
            entry.StationCount,
            entry.FirstSeenAt,
            entry.LastSeenAt,
            entry.UpdatedAt,
            kindsVersion,
            failures,
            failedAt,
            failedVersion);

    [Fact(DisplayName = "BR-CD-004: no entry is estimated again while something is being recorded")]
    public async Task NoEntryIsEstimatedAgainOutsideSpareTime()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        CatalogMatchingJob job = harness.Job();

        harness.Recording = true;
        CatalogMatchingLook recording = await job.LookAsync(CancellationToken.None);

        Assert.Equal(new CatalogMatchingLook(SpareTimeVerdict.Recording, null, false), recording);
        Assert.True(entry.AwaitsReestimation);
        Assert.Equal(0, harness.Catalog.Keeps);
    }

    [Fact(DisplayName = "a recording waiting to be matched is matched before an entry is estimated again")]
    public async Task ARecordingWaitingIsMatchedFirst()
    {
        using CatalogMatchingHarness harness = new();
        CatalogEntry entry = await OutdatedAsync(harness);
        RecordingId waiting = await harness.ReadAsync(Sound(3), 0, "架空のクイズ");
        CatalogMatchingJob job = harness.Job();

        CatalogMatchingLook first = await job.LookAsync(CancellationToken.None);
        CatalogMatchingLook second = await job.LookAsync(CancellationToken.None);

        Assert.Equal(waiting, first.Matched?.Recording);
        Assert.Null(first.Reestimated);
        Assert.Same(entry, second.Reestimated);
    }

    private static string? NiceOfThisThread()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        string stat = File.ReadAllText("/proc/thread-self/stat");

        return stat[(stat.LastIndexOf(')') + 2)..].Split(' ')[16];
    }

    private static readonly TimeSpan Into = TimeSpan.FromSeconds(35);

    private static readonly TimeSpan Heard = TimeSpan.FromSeconds(89);

    private const int Opening = 2_187;

    private const int Song = 5_562;

    private static readonly DateTime Before = Now.AddMinutes(-10);

    private static void MatchedBefore(CatalogMatchingHarness harness, RecordingId recording)
    {
        LearningExtraction record = harness.Records.Row(recording)!;

        record.Matched(Before);
        harness.Records.Hold(record);
    }

    private static CatalogEntry Kept(
        CatalogMatchingHarness harness,
        RecordingId[] recordings,
        CatalogKind kind,
        double confidence,
        TimeSpan into,
        TimeSpan length,
        int kindsVersion)
    {
        CatalogEntryId id = CatalogEntryId.New();
        CatalogOccurrence[] heard =
        [
            .. recordings.Select(recording => harness.Records.Row(recording)!.Programme).Select((programme, at) => CatalogOccurrence.Rehydrate(
                harness.Catalog.Occurrences.Count + at + 1,
                id,
                recordings[at],
                into,
                into + length,
                programme.NetworkId,
                programme.ServiceId,
                programme.SeriesName,
                programme.RecordingStartedAt,
                0.05f,
                null,
                Now)),
        ];
        CatalogEntry entry = CatalogEntry.Rehydrate(
            id,
            kind,
            confidence,
            CatalogDecision.Pattern,
            length,
            CatalogFingerprint.Write(Sound(1).AsSpan(0, (int)(length / SegmentMatcher.Frame))),
            heard.Length,
            1,
            1,
            heard.Min(stretch => stretch.RecordingStartedAt),
            heard.Max(stretch => stretch.RecordingStartedAt),
            Now.AddDays(-1),
            kindsVersion);

        harness.Catalog.Entries.Add(entry);
        harness.Catalog.Occurrences.AddRange(heard);

        return entry;
    }

    private static async Task<CatalogEntry> OutdatedAsync(
        CatalogMatchingHarness harness,
        int kindsVersion = CatalogKinds.FirstVersion,
        bool asTheOpening = false,
        DateTime? matched = null,
        int weeks = 2)
    {
        CatalogEntryId id = CatalogEntryId.New();
        List<CatalogOccurrence> heard = [];

        foreach (int week in Enumerable.Range(1, weeks).Reverse())
        {
            RecordingId recording = await harness.ReadAsync(Sound(10 + week), 7 * week, "架空の物語");
            LearningExtraction record = harness.Records.Row(recording)!;
            record.Matched(matched ?? Now);
            harness.Records.Hold(record);
            heard.Add(CatalogOccurrence.Rehydrate(
                heard.Count + 1,
                id,
                recording,
                Into,
                Into + Heard,
                record.Programme.NetworkId,
                record.Programme.ServiceId,
                record.Programme.SeriesName,
                record.Programme.RecordingStartedAt,
                0.05f,
                null,
                Now));
        }

        CatalogEntry entry = CatalogEntry.Rehydrate(
            id,
            asTheOpening ? CatalogKind.Opening : CatalogKind.Unknown,
            asTheOpening ? 0.8 : null,
            asTheOpening ? CatalogDecision.Pattern : null,
            Heard,
            CatalogFingerprint.Write(Sound(1).AsSpan(0, (int)(Heard / SegmentMatcher.Frame))),
            heard.Count,
            1,
            1,
            heard[0].RecordingStartedAt,
            heard[^1].RecordingStartedAt,
            Now.AddDays(-1),
            kindsVersion);

        harness.Catalog.Entries.Add(entry);
        harness.Catalog.Occurrences.AddRange(heard);

        return entry;
    }

    private static RecordingDetection Detected(RecordingId recording)
        => RecordingDetection.Rehydrate(
            recording,
            SegmentModelVersion.FirstNumber,
            SegmentDetectionState.NothingFound,
            [new SegmentSpan(TimeSpan.Zero, TimeSpan.FromMinutes(CatalogMatchingHarness.Minutes), SegmentKind.Programme, 0.9)],
            0,
            [],
            LearningData.ExtractionVersion,
            Now.AddMinutes(-5),
            Now.AddMinutes(-5));

    private static void Refuse(IReadOnlyCollection<CatalogEntryId> entries, CatalogEntryId refused, Exception thrown)
    {
        if (entries.Contains(refused))
        {
            throw thrown;
        }
    }

    private static void Refuse(RecordingId recording, RecordingId refused, Exception thrown)
    {
        if (recording.Equals(refused))
        {
            throw thrown;
        }
    }

    private static void Reread(CatalogMatchingHarness harness, RecordingId recording, RecordingId heard)
    {
        if (!recording.Equals(heard) || harness.Records.Row(heard) is not { State: LearningExtractionState.Done } kept)
        {
            return;
        }

        ExtractionVersion newer = new(LearningData.ExtractionVersion + 1, ExtractionOrigin.RecordingFile);

        kept.Outdate(newer, Now.AddMinutes(-2));
        kept.Read(newer, Now.AddMinutes(-2));
        kept.Finish(Now.AddMinutes(-1));
        harness.Records.Hold(kept);
    }
}

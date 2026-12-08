using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.CatalogSeries;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CatalogEntryTests
{
    private static readonly DateTime Evening = new(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc);

    private static readonly CatalogSeries Drama = new(1, "架空の物語", Evening);

    private static readonly CatalogSeries Quiz = new(1, "架空のクイズ", Evening.AddHours(3));

    private static readonly CatalogSeries Elsewhere = new(2, "架空の物語", Evening);

    private static readonly uint[] Fifteen = [.. Enumerable.Range(1, 938).Select(value => (uint)value)];

    [Fact(DisplayName = "an entry started from its first stretches is estimated and counted at once")]
    public void AnEntryIsEstimatedWhenStarted()
    {
        CatalogEntryId id = CatalogEntryId.New();

        CatalogEntry entry = CatalogEntry.Start(
            id,
            Fifteen,
            [At(id, Drama.Episode(0), 600, 15), At(id, Elsewhere.Episode(2), 900, 15)],
            SeriesLinks.None,
            Now);

        Assert.Equal(id, entry.Id);
        Assert.Equal(CatalogKind.Cm, entry.Kind);
        Assert.Equal(0.9, entry.Confidence);
        Assert.Equal(CatalogDecision.Pattern, entry.DecidedBy);
        Assert.Equal(TimeSpan.FromMilliseconds(938 * 16), entry.Length);
        Assert.Equal(Fifteen, entry.Frames());
        Assert.Equal(938 * sizeof(uint), entry.Fingerprint.Length);
        Assert.Equal(2, entry.OccurrenceCount);
        Assert.Equal(2, entry.SeriesCount);
        Assert.Equal(2, entry.StationCount);
        Assert.Equal(Drama.Episode(0).RecordingStartedAt, entry.FirstSeenAt);
        Assert.Equal(Elsewhere.Episode(2).RecordingStartedAt, entry.LastSeenAt);
        Assert.Equal(Now, entry.UpdatedAt);
    }

    [Fact(DisplayName = "an entry is estimated again as stretches are added, and counts every stretch it has")]
    public void AnEntryIsEstimatedAgainAsStretchesAreAdded()
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence[] first = [At(id, Drama.Episode(0), 600, 15), At(id, Drama.Episode(1), 900, 15)];
        CatalogEntry entry = CatalogEntry.Start(id, Fifteen, first, SeriesLinks.None, Now);

        Assert.Equal(0.5, entry.Confidence);

        entry.Reestimate([.. first, At(id, Quiz.Episode(3), 600, 15), At(id, Quiz.Episode(4), 600, 7)], SeriesLinks.None, Now.AddHours(1));

        Assert.Equal(0.9, entry.Confidence);
        Assert.Equal(4, entry.OccurrenceCount);
        Assert.Equal(2, entry.SeriesCount);
        Assert.Equal(1, entry.StationCount);
        Assert.Equal(Quiz.Episode(4).RecordingStartedAt, entry.LastSeenAt);
        Assert.Equal(Now.AddHours(1), entry.UpdatedAt);
    }

    [Fact(DisplayName = "the opening's song in another series' advert keeps the entry an opening and makes that stretch alone an advert")]
    public void AnOpeningFragmentInAnotherSeriesIsAnAdvertThere()
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence first = At(id, Drama.Episode(0), 0, 90);
        PlacedOccurrence again = At(id, Drama.Episode(1), 0, 90);
        PlacedOccurrence advertised = At(id, Quiz.Episode(0), 600, 15);
        PlacedOccurrence cutShortAtHome = At(id, Drama.Episode(2), 0, 45);

        CatalogEntry entry = CatalogEntry.Start(id, [.. Enumerable.Range(1, 5625).Select(value => (uint)value)], [first, again, advertised, cutShortAtHome], SeriesLinks.None, Now);

        Assert.Equal(CatalogKind.Opening, entry.Kind);
        Assert.Equal(CatalogDecision.Pattern, entry.DecidedBy);
        Assert.Null(first.Occurrence.KindOverride);
        Assert.Null(again.Occurrence.KindOverride);
        Assert.Equal(SegmentKind.Break, advertised.Occurrence.KindOverride);
        Assert.Null(cutShortAtHome.Occurrence.KindOverride);
    }

    [Theory(DisplayName = "the opening's song in another series is an advert there from a second and a half short of the grid, and not further short")]
    [InlineData(14.0, SegmentKind.Break)]
    [InlineData(13.4, null)]
    public void AnOpeningFragmentIsAnAdvertWithinTheGridWindow(double seconds, SegmentKind? taken)
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence first = At(id, Drama.Episode(0), 0, 90);
        PlacedOccurrence again = At(id, Drama.Episode(1), 0, 90);
        PlacedOccurrence advertised = At(id, Quiz.Episode(0), 600, seconds);

        CatalogEntry.Start(id, [.. Enumerable.Range(1, 5625).Select(value => (uint)value)], [first, again, advertised], SeriesLinks.None, Now);

        Assert.Equal(taken, advertised.Occurrence.KindOverride);
    }

    [Fact(DisplayName = "an override that no longer holds is cleared when the entry is estimated again")]
    public void AnOverrideThatNoLongerHoldsIsCleared()
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence first = At(id, Drama.Episode(0), 0, 90);
        PlacedOccurrence again = At(id, Drama.Episode(1), 0, 90);
        PlacedOccurrence advertised = At(id, Quiz.Episode(0), 600, 15);
        CatalogEntry entry = CatalogEntry.Start(id, [.. Enumerable.Range(1, 5625).Select(value => (uint)value)], [first, again, advertised], SeriesLinks.None, Now);
        SegmentKind? before = advertised.Occurrence.KindOverride;

        entry.Reestimate(
            [PlacedOccurrence.Of(first.Occurrence, null), again, advertised],
            SeriesLinks.None,
            Now.AddHours(1));

        Assert.Equal(SegmentKind.Break, before);
        Assert.Equal(CatalogKind.Unknown, entry.Kind);
        Assert.Null(first.Occurrence.KindOverride);
        Assert.Null(advertised.Occurrence.KindOverride);
    }

    [Fact(DisplayName = "an entry started or estimated again carries the version of the estimation it was estimated with")]
    public void AnEntryCarriesTheVersionOfTheEstimation()
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence[] two = [At(id, Drama.Episode(0), 600, 15), At(id, Drama.Episode(1), 600, 15)];
        CatalogEntry kept = Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.FirstVersion, id: id);

        Assert.Equal(CatalogKinds.Version, CatalogEntry.Start(id, Fifteen, two, SeriesLinks.None, Now).KindsVersion);
        Assert.False(CatalogEntry.Start(id, Fifteen, two, SeriesLinks.None, Now).AwaitsReestimation);
        Assert.True(kept.AwaitsReestimation);

        kept.Reestimate(two, SeriesLinks.None, Now.AddHours(1));

        Assert.Equal(CatalogKinds.Version, kept.KindsVersion);
        Assert.False(kept.AwaitsReestimation);
        Assert.False(Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.Version + 1).AwaitsReestimation);
        Assert.True(Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.Unsettled).AwaitsReestimation);
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.Unsettled - 1));
    }

    [Fact(DisplayName = "BR-CD-005: an entry that could not be estimated again is set aside for an hour, twice as long after each further failure, and is given up at the fourth, waiting for no time")]
    public void AnEntryThatCouldNotBeEstimatedAgainIsSetAsideThenGivenUp()
    {
        CatalogEntry entry = Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.FirstVersion);
        List<(int, DateTime?, DateTime?)> kept = [];
        DateTime failed = Now;

        foreach (int hours in new[] { 1, 2, 4 })
        {
            Assert.True(entry.ReestimationFailed(entry.AsRead(), failed));
            kept.Add((entry.ReestimationFailures, entry.ReestimationFailedAt, entry.ReestimationRetryAt));
            Assert.False(entry.AwaitsReestimationAt(failed.AddHours(hours).AddSeconds(-1)));
            Assert.True(entry.AwaitsReestimationAt(failed.AddHours(hours)));
            failed = failed.AddHours(hours);
        }

        Assert.True(entry.ReestimationFailed(entry.AsRead(), failed));

        Assert.Equal(
            [(1, Now, Now.AddHours(1)), (2, Now.AddHours(1), Now.AddHours(3)), (3, Now.AddHours(3), Now.AddHours(7))],
            kept);
        Assert.Equal(
            (4, (DateTime?)failed, (DateTime?)null, true),
            (entry.ReestimationFailures, entry.ReestimationFailedAt, entry.ReestimationRetryAt, entry.ReestimationGivenUp));
        Assert.True(entry.AwaitsReestimation);
        Assert.False(entry.AwaitsReestimationAt(failed.AddYears(1)));
        Assert.False(entry.ReestimationFailed(entry.AsRead(), failed.AddHours(8)));
        Assert.Equal(Now, entry.UpdatedAt);
    }

    [Fact(DisplayName = "BR-CD-005: a failure to be estimated again is counted only against an entry that waits for it, and an entry estimated again forgets its failures, even once it was given up")]
    public void AnEntryEstimatedAgainForgetsItsFailures()
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence[] two = [At(id, Drama.Episode(0), 600, 15), At(id, Drama.Episode(1), 600, 15)];
        CatalogEntry current = Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern);
        CatalogEntry givenUp = Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.FirstVersion, id: id);

        for (int failure = 0; failure <= CatalogRetry.MostRetries; failure++)
        {
            givenUp.ReestimationFailed(givenUp.AsRead(), Now.AddHours(failure * 8));
        }

        bool wasGivenUp = givenUp.ReestimationGivenUp;
        givenUp.Reestimate(two, SeriesLinks.None, Now.AddDays(2));

        Assert.False(current.ReestimationFailed(current.AsRead(), Now));
        Assert.False(current.AwaitsReestimationAt(Now));
        Assert.True(wasGivenUp);
        Assert.All(
            [current, givenUp],
            entry => Assert.Equal(
                (0, (DateTime?)null, (DateTime?)null, false),
                (entry.ReestimationFailures, entry.ReestimationFailedAt, entry.ReestimationRetryAt, entry.ReestimationGivenUp)));
        Assert.Throws<ArgumentException>(() => givenUp.ReestimationFailed(givenUp.AsRead(), DateTime.SpecifyKind(Now, DateTimeKind.Local)));
    }

    [Fact(DisplayName = "BR-CD-005: a kept entry holds its failures to be estimated again and when it is tried again, and one whose failures and their time disagree is not kept")]
    public void AKeptEntryHoldsItsFailuresToBeEstimatedAgain()
    {
        CatalogEntry twice = Failing(2, Now);

        Assert.Equal((2, (DateTime?)Now, (DateTime?)Now.AddHours(2)), (twice.ReestimationFailures, twice.ReestimationFailedAt, twice.ReestimationRetryAt));
        Assert.True(Failing(CatalogRetry.MostRetries + 1, Now).ReestimationGivenUp);
        Assert.Throws<ArgumentException>(() => Failing(1, null));
        Assert.Throws<ArgumentException>(() => Failing(0, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => Failing(-1, null));
        Assert.Throws<ArgumentException>(() => Failing(1, DateTime.SpecifyKind(Now, DateTimeKind.Local)));
        Assert.Equal(0, Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern).ReestimationFailures);
    }

    [Fact(DisplayName = "BR-CD-005: failures to be estimated again counted under an earlier version of the estimation are not held against the entry once the version is raised, so one given up or set aside waits again at once and its next failure is its first")]
    public void FailuresUnderAnEarlierVersionAreNotHeldAgainstTheEntry()
    {
        int earlier = CatalogKinds.Version - 1;
        CatalogEntry givenUp = Failing(CatalogRetry.MostRetries + 1, Now, earlier);
        CatalogEntry setAside = Failing(2, Now, earlier);
        CatalogEntry current = Failing(CatalogRetry.MostRetries + 1, Now);

        Assert.Equal((false, true), (givenUp.ReestimationGivenUp, givenUp.AwaitsReestimationAt(Now)));
        Assert.True(setAside.AwaitsReestimationAt(Now));
        Assert.Equal((true, false), (current.ReestimationGivenUp, current.AwaitsReestimationAt(Now.AddYears(1))));

        Assert.True(givenUp.ReestimationFailed(givenUp.AsRead(), Now.AddMinutes(1)));

        Assert.Equal(
            (1, (DateTime?)Now.AddMinutes(1), (DateTime?)Now.AddMinutes(61), (int?)CatalogKinds.Version, false),
            (givenUp.ReestimationFailures, givenUp.ReestimationFailedAt, givenUp.ReestimationRetryAt, givenUp.ReestimationFailedVersion, givenUp.ReestimationGivenUp));
    }

    [Fact(DisplayName = "BR-CD-005: a failure to be estimated again is not counted against an entry whose row changed after the failing attempt read it, such as one a change of links put back to wait with no failures")]
    public void AFailureIsNotCountedAgainstAnEntryThatChangedSinceItWasRead()
    {
        CatalogEntryId id = CatalogEntryId.New();
        CatalogEntry read = Failing(1, Now, id: id);
        CatalogEntry putBack = Rehydrated(CatalogKind.Cm, 0.5, CatalogDecision.Pattern, kindsVersion: CatalogKinds.Unsettled, id: id);
        CatalogEntry sameAsRead = Failing(1, Now, id: id);

        Assert.False(putBack.ReestimationFailed(read.AsRead(), Now.AddHours(2)));
        Assert.Equal((0, (DateTime?)null, (int?)null), (putBack.ReestimationFailures, putBack.ReestimationFailedAt, putBack.ReestimationFailedVersion));
        Assert.True(sameAsRead.ReestimationFailed(read.AsRead(), Now.AddHours(2)));
        Assert.Equal(2, sameAsRead.ReestimationFailures);
    }

    private static CatalogEntry Failing(int failures, DateTime? failedAt, int? failedVersion = CatalogKinds.Version, CatalogEntryId? id = null)
        => CatalogEntry.Rehydrate(
            id ?? CatalogEntryId.New(),
            CatalogKind.Cm,
            0.5,
            CatalogDecision.Pattern,
            TimeSpan.FromSeconds(15),
            CatalogFingerprint.Write(Fifteen),
            2,
            1,
            1,
            Evening,
            Evening.AddDays(7),
            Now,
            CatalogKinds.FirstVersion,
            failures,
            failedAt,
            failedAt is null ? null : failedVersion);

    [Fact(DisplayName = "an entry is made of at least two stretches, all of its own")]
    public void AnEntryNeedsTwoStretchesOfItsOwn()
    {
        CatalogEntryId id = CatalogEntryId.New();

        Assert.Throws<ArgumentException>(() => CatalogEntry.Start(id, Fifteen, [At(id, Drama.Episode(0), 600, 15)], SeriesLinks.None, Now));
        Assert.Throws<ArgumentException>(
            () => CatalogEntry.Start(id, Fifteen, [At(id, Drama.Episode(0), 600, 15), At(CatalogEntryId.New(), Drama.Episode(1), 600, 15)], SeriesLinks.None, Now));
    }

    [Fact(DisplayName = "a fingerprint holds at least one frame and no more than three minutes")]
    public void AFingerprintIsBounded()
    {
        CatalogEntryId id = CatalogEntryId.New();
        PlacedOccurrence[] two = [At(id, Drama.Episode(0), 600, 15), At(id, Drama.Episode(1), 600, 15)];

        Assert.Throws<ArgumentException>(() => CatalogEntry.Start(id, [], two, SeriesLinks.None, Now));
        Assert.Throws<ArgumentException>(() => CatalogEntry.Start(id, new uint[CatalogEntry.MostFrames + 1], two, SeriesLinks.None, Now));
    }

    [Fact(DisplayName = "an unknown entry has neither a confidence nor a reason, and every other kind has both")]
    public void AnUnknownEntryHasNoConfidence()
    {
        Assert.Throws<ArgumentException>(() => Rehydrated(CatalogKind.Unknown, 0.5, CatalogDecision.Pattern));
        Assert.Throws<ArgumentException>(() => Rehydrated(CatalogKind.Cm, null, null));
        Assert.Throws<ArgumentException>(() => Rehydrated(CatalogKind.Cm, 0.9, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(CatalogKind.Cm, 1.1, CatalogDecision.Pattern));

        Assert.Equal(CatalogKind.Unknown, Rehydrated(CatalogKind.Unknown, null, null).Kind);
        Assert.Equal(0.9, Rehydrated(CatalogKind.Cm, 0.9, CatalogDecision.Pattern).Confidence);
    }

    [Fact(DisplayName = "a kept entry counts at least two stretches, one series and one station, and was seen in order")]
    public void AKeptEntryHoldsItsCounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(CatalogKind.Cm, 0.9, CatalogDecision.Pattern, occurrences: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rehydrated(CatalogKind.Cm, 0.9, CatalogDecision.Pattern, seriesCount: 0));
        Assert.Throws<ArgumentException>(() => Rehydrated(CatalogKind.Cm, 0.9, CatalogDecision.Pattern, lastSeenAt: Evening.AddDays(-1)));
        Assert.Throws<ArgumentException>(() => Rehydrated(CatalogKind.Cm, 0.9, CatalogDecision.Pattern, lastSeenAt: DateTime.SpecifyKind(Evening, DateTimeKind.Local)));
    }

    private static CatalogEntry Rehydrated(
        CatalogKind kind,
        double? confidence,
        CatalogDecision? decidedBy,
        int occurrences = 2,
        int seriesCount = 1,
        DateTime? lastSeenAt = null,
        int kindsVersion = CatalogKinds.Version,
        CatalogEntryId? id = null)
        => CatalogEntry.Rehydrate(
            id ?? CatalogEntryId.New(),
            kind,
            confidence,
            decidedBy,
            TimeSpan.FromSeconds(15),
            CatalogFingerprint.Write(Fifteen),
            occurrences,
            seriesCount,
            1,
            Evening,
            lastSeenAt ?? Evening.AddDays(7),
            Now,
            kindsVersion);
}

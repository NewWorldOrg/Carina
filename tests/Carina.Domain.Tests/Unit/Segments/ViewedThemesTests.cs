using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeModelTests;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ViewedThemesTests
{
    private const ViewerActionKind Skipped = ViewerActionKind.Skipped;

    private const ViewerActionKind Dismissed = ViewerActionKind.Dismissed;

    private const ViewerActionKind Returned = ViewerActionKind.Returned;

    private static readonly DateTime Evening = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static readonly ThemeCandidate Early = At(40, 150);

    private static readonly ThemeCandidate Right = At(60, 150);

    private static readonly ThemeCandidate Later = At(200, 300);

    private static readonly ThemeCandidate[] Candidates = [Early, Right, Later];

    [Fact(DisplayName = "BR-CD-027: a theme skipped and not come back to teaches the candidate at its end that starts nearest before the press, among those at that end alone")]
    public void ASkipTeachesTheCandidateAtItsEnd()
    {
        ThemeExample example = Assert.Single(Viewed(Pressed(0, Skipped, 63, 150)));

        Assert.Equal([Early, Right], example.Candidates);
        Assert.Equal((1, 0.2), (example.Answer, example.Weight));
    }

    [Theory(DisplayName = "BR-CD-027: a candidate is the one skipped when it ends within 2 seconds of where the viewer was taken and starts no more than a second after the press")]
    [InlineData(63, 152, true)]
    [InlineData(63, 152.1, false)]
    [InlineData(63, 148, true)]
    [InlineData(63, 147.9, false)]
    [InlineData(59, 150, true)]
    [InlineData(58.9, 150, false)]
    [InlineData(140, 150, true)]
    public void TheSkippedPlaceIsTheCandidatesOwn(double from, double to, bool found)
        => Assert.Equal(found ? 1 : 0, ViewedThemes.Of(SegmentKind.Opening, [Right], [Pressed(0, Skipped, from, to)], []).Count);

    [Theory(DisplayName = "BR-CD-027: a candidate with the sponsors' screen after it is the one skipped or sought over whether the viewer landed where the screen starts or where it ends")]
    [InlineData(150)]
    [InlineData(160)]
    public void ASkipLandsBeforeOrAfterTheSponsors(double landed)
    {
        ThemeCandidate sponsored = At(60, 160) with { Place = Right.Place with { SlotEnds = TimeSpan.FromSeconds(160) } };

        Assert.Equal(0, Assert.Single(ViewedThemes.Of(SegmentKind.Opening, [sponsored], [Pressed(0, Skipped, 63, landed)], [])).Answer);
        Assert.Equal(0, Assert.Single(ViewedThemes.Of(SegmentKind.Opening, [sponsored], [], [Sought(0, SeekMeans.Chapter, 60, landed)])).Answer);
    }

    [Fact(DisplayName = "BR-CD-027: of two candidates at one place, one told with the sponsors' screen after it, what viewers skipped or sought over teaches the one whose end before the screen was left out is where they landed, the other left out")]
    public void OfTwoAtOnePlaceTheOneEndingThereIsTaught()
    {
        ThemeCandidate sponsored = At(60, 160) with { Place = Right.Place with { SlotEnds = TimeSpan.FromSeconds(160) } };

        ThemeExample[] taught =
        [
            .. ViewedThemes.Of(SegmentKind.Opening, [sponsored, Right], [Pressed(0, Skipped, 63, 150)], []),
            .. ViewedThemes.Of(SegmentKind.Opening, [sponsored, Right], [], [Sought(0, SeekMeans.Bar, 60, 150)]),
        ];

        Assert.All(taught, example => Assert.Equal((Right, 0), (Assert.Single(example.Candidates), example.Answer)));
        Assert.Equal(2, taught.Length);
    }

    [Fact(DisplayName = "BR-CD-027: a skip the viewer came back from teaches that no candidate at that end is a theme, and is no longer a skip")]
    public void AReturnTeachesThatThereIsNone()
    {
        ThemeExample example = Assert.Single(Viewed(Pressed(0, Skipped, 63, 150), Pressed(20, Returned, 152, 70)));

        Assert.Equal([Early, Right], example.Candidates);
        Assert.Equal((null, 0.2), (example.Answer, example.Weight));
    }

    [Theory(DisplayName = "BR-CD-027: coming back to the last 10 seconds of what was skipped only mends its end, and teaches nothing either way")]
    [InlineData(139.9, 1)]
    [InlineData(140, 0)]
    [InlineData(149, 0)]
    public void AReturnToTheEndTeachesNothing(double landed, int examples)
        => Assert.Equal(examples, Viewed(Pressed(0, Skipped, 63, 150), Pressed(20, Returned, 152, landed)).Count);

    [Fact(DisplayName = "BR-CD-027: a return undoes the last skip of its kind before it that went past where it landed, and each skip is undone once")]
    public void AReturnUndoesTheLastSkip()
    {
        IReadOnlyList<ThemeExample> examples = Viewed(
            Pressed(0, Skipped, 63, 150),
            Pressed(60, Skipped, 205, 300),
            Pressed(70, Returned, 302, 210),
            Pressed(80, Skipped, 63, 150, SegmentKind.Break));

        Assert.Equal([(1, 2), (null, 1)], examples.Select(example => (example.Answer, example.Candidates.Count)).OrderBy(example => example.Answer is null));
        Assert.Equal([null, null], Viewed(Pressed(0, Skipped, 63, 150), Pressed(5, Skipped, 205, 300), Pressed(10, Returned, 302, 210), Pressed(15, Returned, 209, 70)).Select(example => example.Answer));
    }

    [Fact(DisplayName = "BR-CD-027: which skip was the last before a return is told by the time, whatever order they are handed over in")]
    public void TheLastSkipIsToldByTheTime()
    {
        IReadOnlyList<ThemeExample> examples = Viewed(Pressed(60, Skipped, 205, 300), Pressed(0, Skipped, 63, 150), Pressed(70, Returned, 302, 70));

        Assert.Equal([Early, Right], Assert.Single(examples, example => example.Answer is not null).Candidates);
        Assert.Equal([Later], Assert.Single(examples, example => example.Answer is null).Candidates);
    }

    [Fact(DisplayName = "BR-CD-027: a return undoes no skip made after it, and none that ended before where it landed")]
    public void AReturnLeavesOtherSkipsAlone()
    {
        Assert.Equal(1, Assert.Single(Viewed(Pressed(0, Returned, 152, 70), Pressed(5, Skipped, 63, 150))).Answer);
        Assert.Equal(1, Assert.Single(Viewed(Pressed(0, Skipped, 63, 150), Pressed(10, Returned, 302, 210))).Answer);
    }

    [Fact(DisplayName = "BR-CD-027: a return without a skip before it tells no place and teaches nothing")]
    public void AReturnAloneTeachesNothing()
        => Assert.Empty(Viewed(Pressed(0, Returned, 152, 70), Pressed(5, Skipped, 63, 150, SegmentKind.Ending)));

    [Fact(DisplayName = "BR-CD-027: a button closed teaches weakly that no candidate at that end is a theme")]
    public void AClosedButtonTeachesThatThereIsNone()
    {
        ThemeExample example = Assert.Single(Viewed(Pressed(0, Dismissed, 63, 150)));

        Assert.Equal([Early, Right], example.Candidates);
        Assert.Equal((null, 0.1), (example.Answer, example.Weight));
    }

    [Theory(DisplayName = "BR-CD-027: a seek forward teaches the candidate both of whose ends lie within the reach of its means")]
    [InlineData(SeekMeans.Bar, 52, 158, true)]
    [InlineData(SeekMeans.Bar, 51.9, 158, false)]
    [InlineData(SeekMeans.Bar, 68, 142, true)]
    [InlineData(SeekMeans.Bar, 68, 141.9, false)]
    [InlineData(SeekMeans.Key, 68.1, 150, false)]
    [InlineData(SeekMeans.Step, 70, 160, true)]
    [InlineData(SeekMeans.Step, 70, 160.1, false)]
    [InlineData(SeekMeans.Chapter, 62, 148, true)]
    [InlineData(SeekMeans.Chapter, 62.1, 148, false)]
    public void ASeekTeachesTheCandidateItPassedOver(SeekMeans means, double from, double to, bool found)
    {
        IReadOnlyList<ThemeExample> examples = ViewedThemes.Of(SegmentKind.Opening, [Right, Later], [], [Sought(0, means, from, to)]);

        Assert.Equal(found ? [(0, 1, 0.1)] : [], examples.Select(example => (example.Answer!.Value, example.Candidates.Count, example.Weight)));
    }

    [Fact(DisplayName = "BR-CD-027: of several candidates a seek passed over, the one nearest at both ends is taught, among those alone")]
    public void ASeekTeachesTheNearestOfThem()
    {
        ThemeCandidate[] candidates = [At(53, 150), At(61, 151.5), At(66, 156), Later];
        ThemeExample example = Assert.Single(ViewedThemes.Of(SegmentKind.Opening, candidates, [], [Sought(0, SeekMeans.Bar, 60, 152)]));

        Assert.Equal(candidates[..3], example.Candidates);
        Assert.Equal(1, example.Answer);
    }

    [Fact(DisplayName = "BR-CD-027: a seek the viewer came back from teaches nothing, unless it only mended the end")]
    public void AnUndoneSeekTeachesNothing()
    {
        ViewerSeek over = Sought(0, SeekMeans.Bar, 60, 152);

        Assert.Empty(ViewedThemes.Of(SegmentKind.Opening, [Right], [], [over, Back(10, 160, 100)]));
        Assert.Single(ViewedThemes.Of(SegmentKind.Opening, [Right], [], [over, Back(10, 160, 145)]));
    }

    [Fact(DisplayName = "BR-CD-027: what viewers do over and over at one place teaches once, by the heaviest of it")]
    public void TheSameLessonIsTaughtOnce()
    {
        IReadOnlyList<ThemeExample> examples = ViewedThemes.Of(
            SegmentKind.Opening,
            [Right, Later],
            [Pressed(0, Skipped, 63, 150), Pressed(3600, Skipped, 61, 150), Pressed(7200, Dismissed, 62, 150), Pressed(7300, Dismissed, 64, 150)],
            [Sought(9000, SeekMeans.Bar, 60, 150)]);

        Assert.Equal([(0, 0.2), (null, 0.1)], examples.Select(example => (example.Answer, example.Weight)));
    }

    [Fact(DisplayName = "BR-CD-027: nothing is taught without candidates, and only by what is handed over")]
    public void NothingIsTaughtWithoutCandidates()
    {
        Assert.Empty(ViewedThemes.Of(SegmentKind.Opening, [], [Pressed(0, Skipped, 63, 150)], [Sought(0, SeekMeans.Bar, 60, 150)]));
        Assert.Throws<ArgumentNullException>(() => ViewedThemes.Of(SegmentKind.Opening, null!, [], []));
        Assert.Throws<ArgumentNullException>(() => ViewedThemes.Of(SegmentKind.Opening, [], null!, []));
        Assert.Throws<ArgumentNullException>(() => ViewedThemes.Of(SegmentKind.Opening, [], [], null!));
    }

    private static IReadOnlyList<ThemeExample> Viewed(params ViewerAction[] actions) => ViewedThemes.Of(SegmentKind.Opening, Candidates, actions, []);

    private static ViewerAction Pressed(double after, ViewerActionKind action, double from, double to, SegmentKind kind = SegmentKind.Opening)
        => new(Evening.AddSeconds(after), action, kind, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to), 1);

    private static ViewerSeek Sought(double after, SeekMeans means, double from, double to)
        => new(Evening.AddSeconds(after), SeekAction.Forward, means, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));

    private static ViewerSeek Back(double after, double from, double to)
        => new(Evening.AddSeconds(after), SeekAction.Returned, SeekMeans.Bar, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));
}

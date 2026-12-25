using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeModelTests;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeExamplesTests
{
    private static readonly SeriesMember Recording = new(RecordingId.New(), new NetworkId(1), new ServiceId(1), "架空の物語", new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc));

    [Fact(DisplayName = "BR-CD-027: a place the rules decided teaches the candidate at it, and that there is none among the candidates elsewhere")]
    public void ADecidedPlaceTeachesTwice()
    {
        ThemeCandidate[] candidates = [At(20, 100), At(60, 150), At(200, 300)];
        IReadOnlyList<ThemeExample> examples = ThemeExamples.Of(Asked(candidates, Place(60.2, 149.8)));

        Assert.Equal(2, examples.Count);
        Assert.Equal((3, 1, 1d), (examples[0].Candidates.Count, examples[0].Answer, examples[0].Weight));
        Assert.Equal([candidates[2]], examples[1].Candidates);
        Assert.Equal((null, 1d), (examples[1].Answer, examples[1].Weight));
    }

    [Theory(DisplayName = "BR-CD-027: the right answer is the nearest candidate, when it starts and ends within 1.2 seconds of the place")]
    [InlineData(61.2, 150, true)]
    [InlineData(61.3, 150, false)]
    [InlineData(58.8, 150, true)]
    [InlineData(58.7, 150, false)]
    [InlineData(60, 151.2, true)]
    [InlineData(60, 151.3, false)]
    [InlineData(60, 148.8, true)]
    [InlineData(60, 148.7, false)]
    public void TheNearestCandidateIsTheAnswer(double starts, double ends, bool right)
        => Assert.Equal(right ? 1 : null, ThemeExamples.Of(Asked([At(20, 100), At(60, 150)], Place(starts, ends)))[0].Answer);

    [Fact(DisplayName = "BR-CD-027: of several candidates near the place the nearest is the answer, and the others within a second of it are left out")]
    public void TheOthersAtThePlaceAreLeftOut()
    {
        ThemeCandidate[] candidates = [At(59.2, 150), At(60.1, 150), At(60, 151), At(61.2, 150), At(200, 300)];
        ThemeExample example = ThemeExamples.Of(Asked(candidates, Place(60, 150)))[0];

        Assert.Equal([candidates[1], candidates[3], candidates[4]], example.Candidates);
        Assert.Equal(0, example.Answer);
    }

    [Fact(DisplayName = "BR-CD-027: a candidate that ends at the place only without, or only with, the sponsors' screen at its end is at the place")]
    public void ACandidateEndsWithOrWithoutTheSponsors()
    {
        ThemeCandidate sponsored = At(60, 160) with { Place = Place(60, 160) with { Ends = TimeSpan.FromSeconds(150) } };

        Assert.Equal(0, ThemeExamples.Of(Asked([sponsored], Place(60, 150)))[0].Answer);
        Assert.Equal(0, ThemeExamples.Of(Asked([sponsored], Place(60, 160)))[0].Answer);
        Assert.Null(ThemeExamples.Of(Asked([sponsored], Place(60, 155)))[0].Answer);
    }

    [Theory(DisplayName = "BR-CD-027: of two candidates shown at the place, the one that ends there with no sponsors' screen left out is the answer, and the other is left out")]
    [InlineData(150)]
    [InlineData(160)]
    public void TheCandidateThatEndsAtThePlaceIsTheAnswer(double slotEnds)
    {
        ThemeCandidate sponsored = At(60, 160) with { Place = Place(60, 160) with { Ends = TimeSpan.FromSeconds(150) } };
        ThemeCandidate whole = At(60, 150);
        ThemeCandidate later = At(200, 300);

        ThemeExample example = ThemeExamples.Of(Asked([sponsored, whole, later], Place(60, 150) with { SlotEnds = TimeSpan.FromSeconds(slotEnds) }))[0];

        Assert.Equal([whole, later], example.Candidates);
        Assert.Equal(0, example.Answer);
    }

    [Fact(DisplayName = "BR-CD-027: beside a right answer told without the sponsors' screen, the candidate that ends after the screen is left out")]
    public void TheSamePlaceWithItsSponsorsIsLeftOut()
    {
        ThemeCandidate sponsored = At(60, 160) with { Place = Place(60, 160) with { Ends = TimeSpan.FromSeconds(150) } };
        ThemeCandidate later = At(200, 300);

        ThemeExample example = ThemeExamples.Answered([At(60, 160), sponsored, later], sponsored, 1);

        Assert.Equal([sponsored, later], example.Candidates);
        Assert.Equal(0, example.Answer);
    }

    [Theory(DisplayName = "BR-CD-027: a candidate more than 5 seconds of which lie in the place is not elsewhere")]
    [InlineData(145, 245, true)]
    [InlineData(144.9, 245, false)]
    [InlineData(1, 65, true)]
    [InlineData(1, 65.1, false)]
    [InlineData(70, 140, false)]
    public void ElsewhereIsOutsideThePlace(double starts, double ends, bool elsewhere)
    {
        ThemeCandidate other = At(starts, ends);
        IReadOnlyList<ThemeExample> examples = ThemeExamples.Of(Asked([At(60, 150), other], Place(60, 150)));

        Assert.Equal(elsewhere ? [other] : [], examples.Skip(1).SelectMany(example => example.Candidates));
    }

    [Theory(DisplayName = "BR-CD-027: how much of a candidate lies in the place is told with the sponsors' screen at the end of either")]
    [InlineData(155, 255, 255, true)]
    [InlineData(154.9, 255, 255, false)]
    [InlineData(1, 55, 65, true)]
    [InlineData(1, 55, 65.1, false)]
    public void TheSponsorsScreenIsPartOfThePlace(double starts, double ends, double slotEnds, bool elsewhere)
    {
        ThemeCandidate other = At(starts, ends) with { Place = Place(starts, ends) with { SlotEnds = TimeSpan.FromSeconds(slotEnds) } };
        ThemePlace sponsored = Place(60, 150) with { SlotEnds = TimeSpan.FromSeconds(160) };
        IReadOnlyList<ThemeExample> examples = ThemeExamples.Of(Asked([At(60, 150), other], sponsored));

        Assert.Equal(elsewhere ? [other] : [], examples.Skip(1).SelectMany(example => example.Candidates));
    }

    [Fact(DisplayName = "BR-CD-027: a recording without a candidate, or whose theme the rules left undecided and nobody watched, teaches nothing")]
    public void NothingIsTaughtWithoutAnAnswer()
    {
        Assert.Empty(ThemeExamples.Of(Asked([], Place(60, 150))));
        Assert.Empty(ThemeExamples.Of(Asked([At(60, 150)], null)));
    }

    [Fact(DisplayName = "BR-CD-027: what the viewers did teaches only where the rules decided nothing")]
    public void TheViewersTeachWhereTheRulesDidNot()
    {
        ThemeCandidate[] candidates = [At(60, 150)];
        ThemeExample viewed = new(candidates, 0, 0.2);

        Assert.Equal([viewed], ThemeExamples.Of(Asked(candidates, null) with { Viewed = [viewed] }));
        Assert.DoesNotContain(viewed, ThemeExamples.Of(Asked(candidates, Place(60, 150)) with { Viewed = [viewed] }));
    }

    [Theory(DisplayName = "BR-CD-027: the examples of a series with one kind of answer weigh 4 in all at most, each its share")]
    [InlineData(3, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 0.8)]
    [InlineData(8, 0.5)]
    public void ASeriesWeighsFourAtMost(int count, double each)
    {
        ThemeExample right = new([At(60, 150)], 0, 1);
        ThemeExample none = new([At(60, 150)], null, 1);
        IReadOnlyList<ThemeExample> balanced = ThemeExamples.Balanced([.. Enumerable.Repeat(right, count), none, none]);

        Assert.Equal(count + 2, balanced.Count);
        Assert.All(balanced.Where(example => example.Answer is not null), example => Assert.Equal(each, example.Weight, 12));
        Assert.All(balanced.Where(example => example.Answer is null), example => Assert.Equal(1, example.Weight));
    }

    [Fact(DisplayName = "BR-CD-027: lighter examples keep being lighter when a series weighs too much")]
    public void LighterExamplesStayLighter()
    {
        ThemeCandidate[] candidates = [At(60, 150)];
        IReadOnlyList<ThemeExample> balanced = ThemeExamples.Balanced([.. Enumerable.Repeat(new ThemeExample(candidates, null, 1), 7), .. Enumerable.Repeat(new ThemeExample(candidates, null, 0.2), 5)]);

        Assert.Equal(4, balanced.Sum(example => example.Weight), 12);
        Assert.Equal([0.5, 0.1], balanced.Select(example => Math.Round(example.Weight, 12)).Distinct());
    }

    private static ThemeQuestion Asked(IReadOnlyList<ThemeCandidate> candidates, ThemePlace? decided) => new(Recording, SegmentKind.Opening, candidates) { Decided = decided };

    private static ThemePlace Place(double starts, double ends) => new(SegmentKind.Opening, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));
}

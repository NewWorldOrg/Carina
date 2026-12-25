using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeModelTests
{
    [Fact(DisplayName = "BR-CD-026: one candidate whose score is as high as that of no theme is as likely as not")]
    public void AScoreOfNothingIsAsLikelyAsNot()
        => Assert.Equal([0.5], Model().Chances([At(60, 160)]));

    [Theory(DisplayName = "BR-CD-026: the chances of the candidates and of no theme add up to 1, however high or low the scores are")]
    [InlineData(0, 0, 0)]
    [InlineData(1, -2, 3)]
    [InlineData(900, 899, -900)]
    [InlineData(-900, -901, -902)]
    public void TheChancesAddUpToOne(double first, double second, double third)
    {
        IReadOnlyList<double> chances = Model((ThemeClue.Level, 1)).Chances([At(60, 160, first), At(70, 170, second), At(80, 180, third)]);
        double highest = new[] { first, second, third, 0 }.Max();
        double none = Math.Exp(-highest) / (new[] { first, second, third, 0 }.Sum(score => Math.Exp(score - highest)));

        Assert.Equal(1, chances.Sum() + none, 9);
        Assert.All(chances, chance => Assert.InRange(chance, 0, 1));
    }

    [Fact(DisplayName = "BR-CD-026: a score is the intercept and each clue's distance from its mean, in deviations, times its weight")]
    public void AScoreWeighsTheStandardisedClues()
    {
        ThemeModel model = new(
            Each((ThemeClue.Level, 0.5), (ThemeClue.HeadChange, 2)),
            -1,
            Each((ThemeClue.Level, 3)),
            [.. Each((ThemeClue.Level, 4)).Select(deviation => deviation is 0 ? 1 : deviation)]);
        double score = -1 + (0.5 * ((11 - 3) / 4d)) + (2 * 1);

        Assert.Equal(Math.Exp(score) / (1 + Math.Exp(score)), Assert.Single(model.Chances([At(60, 160, 11, headChange: 1)])), 12);
    }

    [Fact(DisplayName = "BR-CD-026: candidates that start and end within a second of each other are one place, and their chances are added")]
    public void OnePlacesChancesAreAdded()
    {
        ThemeAnswer? answer = Model().Answer([At(60, 160), At(61, 159), At(62.1, 160), At(200, 300)]);

        Assert.Equal(new ThemePlace(SegmentKind.Opening, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(160)), answer?.Place);
        Assert.Equal(0.4, answer!.Chance, 9);
    }

    [Fact(DisplayName = "BR-CD-026: the place with the highest chance is the answer, though one candidate elsewhere may score higher")]
    public void TheLikeliestPlaceIsTheAnswer()
    {
        ThemeAnswer? answer = Model((ThemeClue.Level, 1)).Answer([At(200, 300, 0.5), At(60, 160, 0.4), At(60.5, 160.5, 0.3)]);

        Assert.Equal(60, answer?.Place.Starts.TotalSeconds);
    }

    [Fact(DisplayName = "BR-CD-026: of the candidates at the likeliest place, the one that is likeliest alone says where it starts and ends")]
    public void TheLikeliestCandidateSaysWhereThePlaceIs()
    {
        ThemeCandidate[] candidates = [At(60, 160, 0.3), At(60.5, 160.5, 0.4), At(200, 300, 0.4)];
        ThemeModel model = Model((ThemeClue.Level, 1));
        ThemeAnswer? answer = model.Answer(candidates);

        Assert.Equal(candidates[1].Place, answer?.Place);
        Assert.Equal(model.Chances(candidates).Take(2).Sum(), answer!.Chance, 12);
    }

    [Fact(DisplayName = "BR-CD-026: a hardly likely end after the sponsors' screen does not take the screen into the answer, whatever other ends lie beside it")]
    public void AnUnlikelyEndTakesNoSponsorsIn()
    {
        ThemeCandidate[] candidates = [At(60, 157.5, -5), At(60, 158.3, -5), WithSponsors(At(60, 149, 3), 159)];
        ThemeModel model = Model((ThemeClue.Level, 1));
        ThemeAnswer? answer = model.Answer(candidates);

        Assert.Equal(candidates[2].Place, answer?.Place);
        Assert.Equal(model.Chances(candidates).Skip(1).Sum(), answer!.Chance, 12);
    }

    [Theory(DisplayName = "BR-CD-026: a candidate told without the sponsors' screen and one that ends where the screen starts are one place, and the one likelier alone is the answer")]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 1)]
    public void CandidatesShownAlikeAreOnePlace(double sponsored, double plain, int right)
    {
        ThemeCandidate[] candidates = [WithSponsors(At(60, 149, sponsored), 159), At(60, 149.5, plain), At(200, 300, 1)];
        ThemeModel model = Model((ThemeClue.Level, 1));

        foreach (ThemeCandidate[] ordered in new ThemeCandidate[][] { candidates, [candidates[1], candidates[0], candidates[2]] })
        {
            ThemeAnswer? answer = model.Answer(ordered);

            Assert.Equal(candidates[right].Place, answer?.Place);
            Assert.Equal(model.Chances(candidates).Take(2).Sum(), answer!.Chance, 12);
        }
    }

    [Fact(DisplayName = "BR-CD-026: a recording without a candidate has no answer")]
    public void NoCandidateNoAnswer() => Assert.Null(Model().Answer([]));

    [Fact(DisplayName = "BR-CD-026: a model has a weight, a mean and a deviation for every clue, all of them numbers and no deviation of nothing")]
    public void AModelIsWhole()
    {
        double[] every = Each();
        double[] ones = [.. every.Select(_ => 1d)];

        Assert.Throws<ArgumentException>(() => new ThemeModel(every[1..], 0, every, ones));
        Assert.Throws<ArgumentException>(() => new ThemeModel(every, 0, every[1..], ones));
        Assert.Throws<ArgumentException>(() => new ThemeModel(every, 0, every, ones[1..]));
        Assert.Throws<ArgumentException>(() => new ThemeModel(every, 0, every, every));
        Assert.Throws<ArgumentException>(() => new ThemeModel(every, double.NaN, every, ones));
        Assert.Throws<ArgumentException>(() => new ThemeModel(Each((ThemeClue.Level, double.PositiveInfinity)), 0, every, ones));
    }

    private static ThemeCandidate WithSponsors(ThemeCandidate candidate, double slotEnds)
        => candidate with { Place = candidate.Place with { SlotEnds = TimeSpan.FromSeconds(slotEnds) } };

    internal static ThemeModel Model(params (ThemeClue Clue, double Weight)[] weights) => Model(0, weights);

    internal static ThemeModel Model(double intercept, params (ThemeClue Clue, double Weight)[] weights) => new(Each(weights), intercept, Each(), [.. Each().Select(_ => 1d)]);

    internal static ThemeCandidate At(double starts, double ends, double level = 0, double headChange = 0)
        => new(new ThemePlace(SegmentKind.Opening, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends)), Each((ThemeClue.Level, level), (ThemeClue.HeadChange, headChange)));

    internal static double[] Each(params (ThemeClue Clue, double Value)[] given)
    {
        double[] each = new double[Enum.GetValues<ThemeClue>().Length];

        foreach ((ThemeClue clue, double value) in given)
        {
            each[(int)clue] = value;
        }

        return each;
    }
}

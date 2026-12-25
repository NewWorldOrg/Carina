using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeModelTests;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeLearningTests
{
    private static readonly ThemeCandidate[] Two = [At(60, 160, 1), At(200, 300, -1)];

    [Fact(DisplayName = "BR-CD-028: an example whose answer is a candidate makes that one the likeliest, and one whose answer is none of them makes none likely")]
    public void AnExampleTeachesItsAnswer()
    {
        IReadOnlyList<double> right = ThemeLearning.Fit([new ThemeExample(Two, 1, 1)]).Chances(Two);
        IReadOnlyList<double> none = ThemeLearning.Fit([new ThemeExample(Two, null, 1)]).Chances(Two);

        Assert.True(right[1] > right[0]);
        Assert.True(right[1] > 1 - right.Sum());
        Assert.True(1 - none.Sum() > 0.9);
    }

    [Theory(DisplayName = "BR-CD-028: the more an example weighs, the likelier its answer is afterwards")]
    [InlineData(0.1, 0.5)]
    [InlineData(0.5, 1)]
    [InlineData(1, 4)]
    [InlineData(4, 100)]
    public void AHeavierExampleTeachesMore(double light, double heavy)
        => Assert.True(ThemeLearning.Fit([new ThemeExample(Two, 1, light)]).Chances(Two)[1] < ThemeLearning.Fit([new ThemeExample(Two, 1, heavy)]).Chances(Two)[1]);

    [Fact(DisplayName = "BR-CD-028: the means and the deviations are those of every candidate of every example, whatever the examples weigh")]
    public void TheCluesAreMeasuredOverEveryCandidate()
    {
        ThemeModel learned = ThemeLearning.Fit([new ThemeExample([At(60, 160, 1), At(200, 300, 3)], 0, 1), new ThemeExample([At(60, 160, 11)], null, 0.1)]);

        Assert.Equal(5, learned.Means[(int)ThemeClue.Level], 12);
        Assert.Equal(Math.Sqrt((16 + 4 + 36) / 3d), learned.Deviations[(int)ThemeClue.Level], 12);
    }

    [Fact(DisplayName = "BR-CD-028: a clue that is the same in every candidate weighs nothing, and its deviation is 1")]
    public void AClueThatNeverChangesWeighsNothing()
    {
        ThemeModel learned = ThemeLearning.Fit([new ThemeExample([At(60, 160, 1, 1), At(200, 300, 3, 1)], 0, 1)]);

        Assert.Equal(0, learned.Weights[(int)ThemeClue.HeadChange], 12);
        Assert.Equal(1, learned.Means[(int)ThemeClue.HeadChange], 12);
        Assert.Equal(1, learned.Deviations[(int)ThemeClue.HeadChange], 12);
    }

    [Theory(DisplayName = "BR-CD-028: at the model learned, what the examples lose and what the numbers cost balance in every number")]
    [InlineData(0.1)]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(100000)]
    public void NothingIsLeftToGainAtTheModelLearned(double weight)
    {
        ThemeExample[] examples =
        [
            new([At(60, 160, 3), At(200, 300, -1), At(61, 171, 2)], 0, weight),
            new([At(60, 160, 40), At(200, 300, -7)], null, weight / 2),
            new([At(10, 110, -5, 1), At(20, 120, 2)], 0, weight),
        ];

        NothingIsLeftToGain(examples, 1e-4 * Math.Max(1, weight));
    }

    [Fact(DisplayName = "BR-CD-028: a step after which the examples would lose more is halved until they do not, so two examples that pull against each other settle too")]
    public void AStepThatGoesTooFarIsHalved()
        => NothingIsLeftToGain(
            [
                new([At(60, 160, 3)], null, 1),
                new([At(60, 160, 3), At(100, 200), At(200, 300), At(300, 400), At(400, 500), At(500, 600), At(600, 700)], 0, 30),
            ],
            1e-4);

    [Fact(DisplayName = "BR-CD-028: a step is halved as often as it takes, so examples of very different weights settle too")]
    public void AStepIsHalvedAsOftenAsItTakes()
        => NothingIsLeftToGain(
            [
                new([At(60, 160, 1), At(100, 200), At(200, 300, 2), At(300, 400), At(400, 500), At(500, 600)], 3, 10),
                new([At(60, 160, 10, 3), At(200, 300, 5, 3), At(300, 400, 5), At(400, 500, 40, 1)], 0, 10000),
            ],
            1);

    [Fact(DisplayName = "BR-CD-028: the same examples make the same model, in whatever order the days brought them")]
    public void TheSameExamplesMakeTheSameModel()
    {
        ThemeExample[] examples = [new([At(60, 160, 3), At(200, 300, -1)], 0, 1), new([At(60, 160, 4)], null, 0.5), new([At(70, 170, -2)], 0, 1)];
        ThemeModel one = ThemeLearning.Fit(examples);
        ThemeModel other = ThemeLearning.Fit([.. examples.Reverse()]);

        Assert.Equal(one.Weights, ThemeLearning.Fit(examples).Weights);
        Assert.All(one.Weights.Zip(other.Weights), pair => Assert.Equal(pair.First, pair.Second, 6));
    }

    [Fact(DisplayName = "BR-CD-028: clues far from any other leave the numbers finite")]
    public void FarCluesLeaveFiniteNumbers()
    {
        ThemeModel learned = ThemeLearning.Fit([new ThemeExample([At(60, 160, 1e9), At(200, 300, -5)], 1, 1), new ThemeExample([At(60, 160, 5)], null, 1e6), new ThemeExample([At(60, 160, 5)], 0, 1e6)]);

        Assert.All(learned.Weights.Append(learned.Intercept), number => Assert.True(double.IsFinite(number)));
    }

    [Fact(DisplayName = "BR-CD-028: nothing is learned without an example")]
    public void NothingIsLearnedWithoutAnExample()
    {
        Assert.Throws<ArgumentNullException>(() => ThemeLearning.Fit(null!));
        Assert.Throws<ArgumentException>(() => ThemeLearning.Fit([]));
    }

    [Fact(DisplayName = "BR-CD-027: an example has candidates, an answer among them or none, and a weight above 0")]
    public void AnExampleIsWhole()
    {
        ThemeCandidate[] candidates = [At(60, 160)];

        Assert.Throws<ArgumentNullException>(() => new ThemeExample(null!, null, 1));
        Assert.Throws<ArgumentException>(() => new ThemeExample([], null, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ThemeExample(candidates, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ThemeExample(candidates, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ThemeExample(candidates, null, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ThemeExample(candidates, null, double.NaN));
    }

    private static void NothingIsLeftToGain(IReadOnlyList<ThemeExample> examples, double within)
    {
        ThemeModel learned = ThemeLearning.Fit(examples);

        Assert.All(Enumerable.Range(0, ThemeModel.Clues + 1), number => Assert.InRange(Math.Abs(Slope(learned, examples, number)), 0, within));
    }

    private static double Slope(ThemeModel model, IReadOnlyList<ThemeExample> examples, int number)
    {
        const double Step = 1e-5;

        return (Cost(Nudged(model, number, Step), examples) - Cost(Nudged(model, number, -Step), examples)) / (2 * Step);
    }

    private static ThemeModel Nudged(ThemeModel model, int number, double by)
        => new(
            [.. model.Weights.Select((weight, clue) => clue == number ? weight + by : weight)],
            number == ThemeModel.Clues ? model.Intercept + by : model.Intercept,
            model.Means,
            model.Deviations);

    private static double Cost(ThemeModel model, IReadOnlyList<ThemeExample> examples)
    {
        double lost = examples.Sum(example =>
        {
            IReadOnlyList<double> chances = model.Chances(example.Candidates);

            return -example.Weight * Math.Log(example.Answer is int right ? chances[right] : 1 - chances.Sum());
        });

        return lost + (0.3 * model.Weights.Sum(weight => weight * weight) / 2) + (0.001 * model.Intercept * model.Intercept / 2);
    }
}

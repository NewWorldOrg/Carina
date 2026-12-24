using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeFiguresTests
{
    [Theory(DisplayName = "BR-CD-029: a kind is answered for when 10 places of 3 series were answered rightly, and 9 answers of 10 are right")]
    [InlineData(10, 3, 0.9, true)]
    [InlineData(9, 3, 1, false)]
    [InlineData(10, 2, 1, false)]
    [InlineData(10, 3, 0.89, false)]
    [InlineData(20, 5, 1, true)]
    [InlineData(0, 0, 0, false)]
    public void TheFiguresAreEnough(int right, int series, double share, bool enough)
    {
        ThemeFigures figures = new(right, series, share);

        Assert.Equal(enough, figures.AreEnough);
        Assert.Equal(enough ? [SegmentKind.Opening] : [], new LearningFigures(figures, null).Enough);
        Assert.Equal(enough ? [SegmentKind.Ending] : [], new LearningFigures(null, figures).Enough);
        Assert.Equal(enough ? [SegmentKind.Opening, SegmentKind.Ending] : [], new LearningFigures(figures, figures).Enough);
    }

    [Theory(DisplayName = "BR-CD-029: how far a kind has come is the part it has of what it is furthest from: 10 places, 3 series or 9 answers of 10 right")]
    [InlineData(0, 0, 0, 0)]
    [InlineData(4, 2, 1, 0.4)]
    [InlineData(8, 2, 1, 2.0 / 3)]
    [InlineData(12, 3, 0.81, 0.9)]
    [InlineData(9, 3, 0.45, 0.5)]
    [InlineData(10, 3, 0.9, 1)]
    [InlineData(40, 12, 1, 1)]
    public void HowFarAKindHasComeIsWhatItIsFurthestFrom(int right, int series, double share, double progress)
    {
        ThemeFigures figures = new(right, series, share);

        Assert.Equal(progress, figures.Progress, 12);
        Assert.Equal(figures.AreEnough, figures.Progress >= 1);
    }

    [Fact(DisplayName = "BR-CD-029: the figures are those of the opening and of the ending alone")]
    public void OnlyTheThemesHaveFigures()
    {
        LearningFigures figures = new(new ThemeFigures(1, 1, 1), new ThemeFigures(2, 2, 1));

        Assert.Equal((figures.Opening, figures.Ending), (figures.Of(SegmentKind.Opening), figures.Of(SegmentKind.Ending)));
        Assert.Equal((null, null), (LearningFigures.None.Of(SegmentKind.Opening), LearningFigures.None.Of(SegmentKind.Ending)));
        Assert.Throws<ArgumentOutOfRangeException>(() => figures.Of(SegmentKind.Break));
    }
}

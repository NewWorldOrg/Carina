using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeStandingTests
{
    private static readonly SegmentKind[] Neither = [];

    private static readonly SegmentKind[] Opening = [SegmentKind.Opening];

    private static readonly SegmentKind[] Ending = [SegmentKind.Ending];

    private static readonly SegmentKind[] Both = [SegmentKind.Opening, SegmentKind.Ending];

    public static TheoryData<SegmentKind[], SegmentKind[], LearnedUse, LearnedUse> Uses => new()
    {
        { Neither, Neither, LearnedUse.Preparing, LearnedUse.Preparing },
        { Ending, Ending, LearnedUse.Preparing, LearnedUse.InUse },
        { Both, Both, LearnedUse.InUse, LearnedUse.InUse },
        { Opening, Both, LearnedUse.InUse, LearnedUse.Paused },
        { Neither, Ending, LearnedUse.Preparing, LearnedUse.Paused },
        { Neither, Both, LearnedUse.Paused, LearnedUse.Paused },
    };

    [Theory(DisplayName = "BR-CD-029: what was learned is in use for the kinds the model in use answers for, paused for those only an earlier model answered for, and being prepared for the others, each as far along as the round that tried it found")]
    [MemberData(nameof(Uses))]
    public void AKindIsInUsePausedOrPrepared(SegmentKind[] answered, SegmentKind[] ever, LearnedUse opening, LearnedUse ending)
    {
        AdoptedModel? inUse = answered.Length is 0 ? null : HandMadeModels.Answering(2, answered);
        LearningFigures tried = new(new ThemeFigures(12, 3, 0.96), new ThemeFigures(4, 2, 0.9));

        Assert.Equal(
            (new ThemeStanding(opening, 1), new ThemeStanding(ending, 0.4)),
            (ThemeStanding.Of(SegmentKind.Opening, inUse, ever, tried), ThemeStanding.Of(SegmentKind.Ending, inUse, ever, tried)));
    }

    [Fact(DisplayName = "BR-CD-029: a kind no round tried has come no way at all, also when the other kind was tried")]
    public void AKindNoRoundTriedHasComeNoWay()
    {
        ThemeStanding untried = new(LearnedUse.Preparing, 0);

        Assert.Equal(untried, ThemeStanding.Of(SegmentKind.Opening, null, Neither, null));
        Assert.Equal(untried, ThemeStanding.Of(SegmentKind.Ending, null, Neither, LearningFigures.None));
        Assert.Equal(untried, ThemeStanding.Of(SegmentKind.Ending, null, Neither, new LearningFigures(new ThemeFigures(12, 3, 0.96), null)));
    }

    [Theory(DisplayName = "only the opening and the ending stand as learned")]
    [InlineData(SegmentKind.Programme)]
    [InlineData(SegmentKind.Break)]
    public void OnlyTheThemesStand(SegmentKind kind)
        => Assert.Throws<ArgumentOutOfRangeException>(() => ThemeStanding.Of(kind, null, Neither, LearningFigures.None));
}

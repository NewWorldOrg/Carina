using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SponsorLettersSearchTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-CD-037: where the letters stand is told in a picture a third the size, with their size and the way between them")]
    public void WhereTheLettersStandIsTold()
    {
        SponsorLettersPlace best = SponsorLettersSearch.In(PaintedPicture.Busy(1).Write("提供", 900, 300, 84, 1.75).Taken(), Cancel)[0];

        Assert.InRange(best.CentreX, 299, 301);
        Assert.InRange(best.CentreY, 99, 101);
        Assert.InRange(best.Size, 26, 29);
        Assert.InRange(best.Gap, 47, 51);
        Assert.InRange(best.Likeness, SponsorLettersSearch.LeastLikeness, 1);
    }

    [Fact(DisplayName = "BR-CD-037: two pairs in one picture are both told, the likelier first, each of them once")]
    public void TwoPairsAreBothTold()
    {
        IReadOnlyList<SponsorLettersPlace> found = SponsorLettersSearch.In(PaintedPicture.Plain(90).Write("提供", 300, 200, 84, 1.75).Write("提供", 1200, 800, 66, 1.4).Taken(), Cancel);

        Assert.Equal(2, found.Count(place => Math.Abs(place.CentreX - (place.CentreY < 180 ? 100 : 400)) <= 2));
        Assert.Equal(found.OrderByDescending(place => place.Likeness), found);
        Assert.InRange(found.Count, 2, SponsorLettersSearch.AtMostInAPicture);
    }

    [Fact(DisplayName = "BR-CD-037: nothing is found in a picture without letters")]
    public void NothingIsFoundWithoutLetters()
        => Assert.Empty(SponsorLettersSearch.In(PaintedPicture.Plain(128).Taken(), Cancel));
}

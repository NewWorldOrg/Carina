using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LetterEdgesTests
{
    [Fact(DisplayName = "BR-CD-037: a letter is likest itself where it stands, and is told the same alone and along its row")]
    public void ALetterIsLikestItselfWhereItStands()
    {
        LetterEdges edges = LetterEdges.Of(PaintedPicture.Plain(60).Write("提", 960, 540, 84).Taken());
        int side = LetterEdges.SideOf(28);
        float[] template = LetterEdges.Template(LetterShapes.OfTheSponsors, '提', 28);
        float[] along = edges.LikenessAlong(180 - (side / 2), template, side);
        int likest = along.IndexOf(along.Max());

        Assert.Equal(LetterEdges.Width - side + 1, along.Length);
        Assert.InRange(likest, 320 - (side / 2) - 1, 320 - (side / 2) + 1);
        Assert.InRange(along[likest], 0.6f, 1);
        Assert.Equal(along[likest], edges.LikenessAt(likest, 180 - (side / 2), template, side), 3);
    }

    [Fact(DisplayName = "BR-CD-037: a flat picture is like no letter, and a picture not some whole times 640 by 360 is refused")]
    public void AFlatPictureIsLikeNoLetter()
    {
        LetterEdges edges = LetterEdges.Of(new GreyPicture(640, 360, new byte[640 * 360]));

        Assert.All(edges.LikenessAlong(0, LetterEdges.Template(LetterShapes.OfTheSponsors, '供', 28), LetterEdges.SideOf(28)), likeness => Assert.Equal(0, likeness, 3));
        Assert.Throws<ArgumentException>(() => LetterEdges.Of(new GreyPicture(1440, 1080, new byte[1440 * 1080])));
        Assert.Throws<ArgumentException>(() => LetterEdges.Of(new GreyPicture(320, 180, new byte[320 * 180])));
    }
}

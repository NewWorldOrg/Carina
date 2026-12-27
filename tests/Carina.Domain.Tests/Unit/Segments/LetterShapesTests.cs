using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LetterShapesTests
{
    [Fact(DisplayName = "BR-CD-037: about 3,000 kanji and kana are kept once each with a shape of their own, and the two letters of the sponsors in a larger one")]
    public void TheLettersAreKeptOnceEach()
    {
        LetterShapes all = LetterShapes.All;
        LetterShapes sponsors = LetterShapes.OfTheSponsors;

        Assert.Equal((28, 24, "提供", 112, 96), (all.Side, all.Size, sponsors.Letters, sponsors.Side, sponsors.Size));
        Assert.InRange(all.Letters.Length, 3000, 3100);
        Assert.Equal(all.Letters.Length, all.Letters.Distinct().Count());
        Assert.All("提供編集習近堤捷洪併あア", letter => Assert.Contains(letter, all.Letters));
        Assert.Equal(all.Letters.Length, Enumerable.Range(0, all.Letters.Length).Select(at => Convert.ToHexString(all[at].Lights)).Distinct().Count());
    }

    [Fact(DisplayName = "BR-CD-037: the small and the large shape of a letter are the same letter")]
    public void TheSmallAndTheLargeShapeAreTheSame()
    {
        float[] large = LetterVectors.Normal(LetterShapes.OfTheSponsors['提'].Area(0, 0, 112, 28), 1);

        Assert.InRange(LetterVectors.Dot(large, LetterVectors.Normal(LetterShapes.All['提'].Area(0, 0, 28, 28), 1)), 0.95f, 1.001f);
        Assert.InRange(LetterVectors.Dot(large, LetterVectors.Normal(LetterShapes.All['供'].Area(0, 0, 28, 28), 1)), -1, 0.7f);
        Assert.Throws<ArgumentOutOfRangeException>(() => LetterShapes.OfTheSponsors['編']);
    }
}

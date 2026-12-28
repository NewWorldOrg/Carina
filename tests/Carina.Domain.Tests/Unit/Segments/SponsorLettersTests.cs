using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SponsorLettersTests
{
    private const string Sponsors = "提供";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Theory(DisplayName = "BR-CD-037: the letters staying in one place over two pictures are seen, whatever their size, their place, the way between them and what moves behind them")]
    [InlineData(66, 1.4, true)]
    [InlineData(84, 1.75, true)]
    [InlineData(99, 1.95, true)]
    [InlineData(84, 1.75, false)]
    public void TheLettersStayingAreSeen(int size, double apart, bool outlined)
        => Assert.True(Shown(Written(1, size, apart, outlined), Written(2, size, apart, outlined)));

    [Fact(DisplayName = "BR-CD-037: letters in one picture alone, or in two places of two pictures, are not taken for a sponsor screen")]
    public void LettersThatDoNotStayAreNotSeen()
    {
        GreyPicture written = Written(1, 84, 1.75, true);

        Assert.False(Shown());
        Assert.False(Shown(written));
        Assert.False(Shown(written, PaintedPicture.Busy(2).Taken()));
        Assert.False(Shown(written, PaintedPicture.Busy(2).Write(Sponsors, 900, 700, 84, 1.75).Taken()));
    }

    [Theory(DisplayName = "BR-CD-037: other pairs of letters are not the sponsors', also where one of them is")]
    [InlineData("編集")]
    [InlineData("習近")]
    [InlineData("提案")]
    [InlineData("供提")]
    public void OtherLettersAreNotTheSponsors(string text)
        => Assert.False(Shown(Other(1, text), Other(2, text)));

    [Fact(DisplayName = "BR-CD-037: a letter may rank second, so that two letters each second only to the sponsors' are read as theirs")]
    public void ALetterMayRankSecond()
        => Assert.True(Shown(Other(1, "堤洪"), Other(2, "堤洪")));

    [Fact(DisplayName = "BR-CD-037: a reading given up ends before its pictures are read")]
    public void AReadingGivenUpEnds()
        => Assert.Throws<OperationCanceledException>(() => SponsorLetters.AreShown([PaintedPicture.Plain(16).Taken()], new CancellationToken(true)));

    private static bool Shown(params GreyPicture[] pictures) => SponsorLetters.AreShown(pictures, Cancel);

    private static GreyPicture Written(int seed, int size, double apart, bool outlined) => PaintedPicture.Busy(seed).Write(Sponsors, 850, 220, size, apart, outlined).Taken();

    private static GreyPicture Other(int seed, string text) => PaintedPicture.Busy(seed).Write(text, 850, 220, 84, 1.75).Taken();
}

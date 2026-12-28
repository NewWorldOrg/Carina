using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LetterRankingTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Theory(DisplayName = "BR-CD-037: a letter written in a picture ranks first of all the letters kept, and another letter in its place is not among the first fifty")]
    [InlineData('提', '編')]
    [InlineData('供', '習')]
    [InlineData('集', '供')]
    public void ALetterRanksFirstWhereItIsWritten(char written, char other)
    {
        GreyPicture picture = PaintedPicture.Busy(3).Write(written.ToString(), 600, 400, 84).Taken();

        IReadOnlyList<int> ranks = LetterRanking.Of([Seen(picture, written), Seen(picture, other)], LetterShapes.All, 50, Cancel);

        Assert.Equal([1, 51], ranks);
    }

    [Fact(DisplayName = "BR-CD-037: a ranking given up ends")]
    public void ARankingGivenUpEnds()
        => Assert.Throws<OperationCanceledException>(() => LetterRanking.Of([Seen(PaintedPicture.Plain(16).Taken(), '提')], LetterShapes.All, 2, new CancellationToken(true)));

    private static LetterSeen Seen(GreyPicture picture, char letter) => new(picture, letter, 602, 398, 82, 3);
}

using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SponsorLettersPlaceTests
{
    private static readonly SponsorLettersPlace Place = new(269, 59, 32, 61, 0.6f);

    [Theory(DisplayName = "BR-CD-037: letters stay where they are when their middle and the way between them move by three points at most")]
    [InlineData(269, 59, 32, 61, true)]
    [InlineData(267, 57, 34, 62, true)]
    [InlineData(272, 62, 32, 64, true)]
    [InlineData(273, 59, 32, 61, false)]
    [InlineData(269, 63, 32, 61, false)]
    [InlineData(269, 59, 32, 65, false)]
    public void LettersStayWithinThreePoints(int x, int y, int size, int gap, bool same)
        => Assert.Equal(same, Place.IsTheSameAs(new SponsorLettersPlace(x, y, size, gap, 0.7f)));
}

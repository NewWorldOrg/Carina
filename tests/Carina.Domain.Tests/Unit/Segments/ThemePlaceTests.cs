using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemePlaceTests
{
    [Theory(DisplayName = "BR-CD-021, BR-CD-023: two places are the same one when both their starts and their ends are within a second")]
    [InlineData(61, 151, true)]
    [InlineData(59, 149, true)]
    [InlineData(61.01, 150, false)]
    [InlineData(58.99, 150, false)]
    [InlineData(60, 151.01, false)]
    [InlineData(60, 148.99, false)]
    public void PlacesWithinASecondAreTheSame(double starts, double ends, bool same)
        => Assert.Equal(same, Place(60, 150).IsTheSamePlaceAs(Place(starts, ends)));

    [Fact(DisplayName = "BR-CD-021: a sponsor's screen left out of one of them makes no other place of it")]
    public void ASponsorsScreenMakesNoOtherPlace()
    {
        ThemePlace whole = Place(60, 150);
        ThemePlace without = Place(60, 140) with { SlotEnds = TimeSpan.FromSeconds(150) };

        Assert.True(whole.IsTheSamePlaceAs(without));
        Assert.True(without.IsTheSamePlaceAs(whole));
        Assert.False(without.IsTheSamePlaceAs(Place(60, 140)));
    }

    [Theory(DisplayName = "BR-CD-026: a theme told without its sponsors' screen is the one that ends there, and the one that ends after the screen")]
    [InlineData(60, 150, true)]
    [InlineData(60, 151, true)]
    [InlineData(60, 151.01, false)]
    [InlineData(60, 140, true)]
    [InlineData(60, 139, true)]
    [InlineData(60, 138.99, false)]
    [InlineData(60, 145, false)]
    [InlineData(61, 140, true)]
    [InlineData(61.01, 140, false)]
    [InlineData(61.01, 150, false)]
    public void AThemeIsTheSameWithOrWithoutItsSponsors(double starts, double ends, bool same)
    {
        ThemePlace without = Place(60, 140) with { SlotEnds = TimeSpan.FromSeconds(150) };

        Assert.Equal(same, without.IsTheSameThemeAs(Place(starts, ends)));
        Assert.Equal(same, Place(starts, ends).IsTheSameThemeAs(without));
    }

    [Theory(DisplayName = "BR-CD-029: two themes are shown alike when they start and end within a second of each other, the sponsors' screen left out of both")]
    [InlineData(61, 141, true)]
    [InlineData(59, 139, true)]
    [InlineData(61.01, 140, false)]
    [InlineData(60, 141.01, false)]
    [InlineData(60, 150, false)]
    public void ThemesAreShownAlikeWithinASecond(double starts, double ends, bool alike)
    {
        ThemePlace without = Place(60, 140) with { SlotEnds = TimeSpan.FromSeconds(150) };

        Assert.Equal(alike, without.IsShownAs(Place(starts, ends)));
        Assert.Equal(alike, Place(starts, ends).IsShownAs(without));
    }

    [Theory(DisplayName = "BR-CD-023: a place holds most of a song when more than half of the song lies in it, a sponsor's screen at its end included")]
    [InlineData(100, 200, false)]
    [InlineData(99.9, 199.9, true)]
    [InlineData(10, 110, false)]
    [InlineData(10.1, 110.1, true)]
    [InlineData(200, 260, false)]
    [InlineData(80, 120, true)]
    public void APlaceHoldsMostOfASong(double starts, double ends, bool most)
        => Assert.Equal(most, (Place(60, 140) with { SlotEnds = TimeSpan.FromSeconds(150) }).HoldsMostOf(Place(starts, ends)));

    [Fact(DisplayName = "a place is compared with another place alone")]
    public void APlaceIsComparedWithAnother()
    {
        Assert.Throws<ArgumentNullException>(() => Place(60, 150).IsTheSamePlaceAs(null!));
        Assert.Throws<ArgumentNullException>(() => Place(60, 150).IsTheSameThemeAs(null!));
        Assert.Throws<ArgumentNullException>(() => Place(60, 150).IsShownAs(null!));
        Assert.Throws<ArgumentNullException>(() => Place(60, 150).HoldsMostOf(null!));
    }

    private static ThemePlace Place(double starts, double ends) => new(SegmentKind.Opening, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));
}

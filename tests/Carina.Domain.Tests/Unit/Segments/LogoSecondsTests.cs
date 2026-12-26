using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.SyntheticCorners;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LogoSecondsTests
{
    private const int Length = 600;

    private static readonly int[] TheCorner = Rectangle(1, 12, 0, 18, 9);

    [Theory(DisplayName = "BR-CD-015: the logo is gone from a stretch when it is not shown in at least 85% of the seconds between its cuts, read 0.6 of a second away from them")]
    [InlineData(0, true)]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(98, false)]
    public void TheLogoIsGoneWhenItIsSeldomShown(int shown, bool gone)
    {
        LogoSeconds logo = Learned().Read(Drawn(Length, TopRight, second => second is < 300 or >= 400 || second < 301 + shown, 2));

        Assert.Equal(gone, logo.IsGone(Seconds(300), Seconds(400)));
    }

    [Theory(DisplayName = "BR-CD-014: the logo stays as usual through a stretch when at least 85% of it is drawn on average and nothing else fills the corner around it")]
    [InlineData(98, true)]
    [InlineData(86, true)]
    [InlineData(82, false)]
    [InlineData(0, false)]
    public void TheLogoStaysWhenItIsDrawnThroughTheStretch(int shown, bool stays)
    {
        LogoSeconds logo = Learned().Read(Drawn(Length, TopRight, second => second is >= 301 && second < 301 + shown, 3));

        Assert.Equal(stays, logo.StaysAsUsual(Seconds(300), Seconds(400)));
    }

    [Fact(DisplayName = "BR-CD-014: a picture that fills the corner with outlines draws the logo's blocks too, and is not the logo staying as usual")]
    public void ACornerFullOfOutlinesIsNotTheLogo()
    {
        CornerLogo learned = Learned();

        Assert.False(learned.Read(Drawn(Length, TheCorner, _ => true, 4)).StaysAsUsual(Seconds(300), Seconds(400)));
        Assert.True(learned.Read(Drawn(Length, [.. TheCorner.Take(18), .. TopRight], _ => true, 5)).StaysAsUsual(Seconds(300), Seconds(400)));
    }

    [Fact(DisplayName = "BR-CD-014: the logo is drawn through a stretch when at least 85% of it is on average, whatever else fills the corner around it")]
    public void TheLogoIsDrawnThroughAStretchWhateverIsAroundIt()
    {
        CornerLogo learned = Learned();

        Assert.True(learned.Read(Drawn(Length, TheCorner, _ => true, 4)).IsDrawnThrough(Seconds(300), Seconds(400)));
        Assert.True(learned.Read(Drawn(Length, TopRight, second => second is >= 301 and < 387, 3)).IsDrawnThrough(Seconds(300), Seconds(400)));
        Assert.False(learned.Read(Drawn(Length, TopRight, second => second is >= 301 and < 383, 3)).IsDrawnThrough(Seconds(300), Seconds(400)));
        Assert.False(learned.Read(Drawn(320, TopRight, _ => true, 7)).IsDrawnThrough(Seconds(300), Seconds(400)));
        Assert.False(learned.Read(Drawn(Length, TopRight, _ => true, 7)).IsDrawnThrough(Seconds(300), Seconds(301)));
    }

    [Theory(DisplayName = "BR-CD-031: the logo stays for long in a stretch when it stays as usual through ten seconds in a row, read 0.6 of a second away from the cuts")]
    [InlineData(350, 360, true)]
    [InlineData(350, 359, true)]
    [InlineData(350, 358, false)]
    [InlineData(391, 401, true)]
    [InlineData(392, 402, false)]
    [InlineData(292, 302, false)]
    public void TheLogoStaysForLongThroughTenSecondsInARow(int from, int to, bool stays)
    {
        LogoSeconds logo = Learned().Read(Drawn(Length, TopRight, second => second >= from && second < to, 8));

        Assert.Equal(stays, logo.StaysAsUsualForLong(Seconds(300), Seconds(400)));
    }

    [Fact(DisplayName = "BR-CD-031: seconds of the logo that do not follow one another are not long, nor is a picture that fills the corner with outlines, nor a stretch of fewer than ten seconds")]
    public void OnlyTheLogoItselfInARowStaysForLong()
    {
        CornerLogo learned = Learned();
        LogoSeconds always = learned.Read(Drawn(Length, TopRight, _ => true, 9));

        Assert.False(learned.Read(Drawn(Length, TopRight, second => second % 5 < 4, 10)).StaysAsUsualForLong(Seconds(300), Seconds(400)));
        Assert.False(learned.Read(Drawn(Length, TheCorner, _ => true, 11)).StaysAsUsualForLong(Seconds(300), Seconds(400)));
        Assert.True(always.StaysAsUsualForLong(Seconds(300), Seconds(311)));
        Assert.False(always.StaysAsUsualForLong(Seconds(300), Seconds(310)));
    }

    [Fact(DisplayName = "where no outline was read the logo is known neither to be gone nor to stay, and nothing is told of a stretch too short to be read between its cuts")]
    public void WhatWasNotReadTellsNothing()
    {
        LogoSeconds gone = Learned().Read(Drawn(320, TopRight, _ => false, 6));
        LogoSeconds stays = Learned().Read(Drawn(320, TopRight, _ => true, 7));

        Assert.True(gone.IsGone(Seconds(300), Seconds(320)));
        Assert.False(gone.IsGone(Seconds(300), Seconds(400)));
        Assert.True(stays.StaysAsUsual(Seconds(300), Seconds(320)));
        Assert.False(stays.StaysAsUsual(Seconds(300), Seconds(400)));
        Assert.False(gone.IsGone(Seconds(300), Seconds(301)));
        Assert.False(stays.StaysAsUsual(Seconds(300), Seconds(301)));
    }

    private static CornerLogo Learned()
        => CornerLogo.Learn(Drawn(Length, TopRight, second => second is not (>= 300 and < 360), 1), [new AdvertStretch(Seconds(300), Seconds(360))], new AdvertStretch(TimeSpan.Zero, Seconds(Length)))!;

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}

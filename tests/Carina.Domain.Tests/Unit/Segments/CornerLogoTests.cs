using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.SyntheticCorners;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class CornerLogoTests
{
    private const int Length = 600;

    private static readonly AdvertStretch Pod = Stretch(300, 360);

    private static readonly AdvertStretch Whole = Stretch(0, Length);

    [Fact(DisplayName = "BR-CD-012: what is drawn at one place in a corner through the programme and gone in its adverts is the recording's logo, seen in the seconds it is drawn in and in no other")]
    public void WhatIsGoneInTheAdvertsIsTheLogo()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not (>= 300 and < 420), 1);

        CornerLogo logo = CornerLogo.Learn(outlines, [Pod], Whole)!;

        Assert.Equal(TopRight.Order(), logo.Blocks.Order());
        Assert.Equal(Enumerable.Range(0, Length).Select(second => second is not (>= 300 and < 420)), logo.Read(outlines).Shown);
    }

    [Fact(DisplayName = "BR-CD-012: what stays in a corner through the adverts too is no logo")]
    public void WhatStaysThroughTheAdvertsIsNoLogo()
        => Assert.Null(CornerLogo.Learn(Drawn(Length, TopRight, _ => true, 2), [Pod], Whole));

    [Theory(DisplayName = "BR-CD-012: a logo is drawn in at least six tenths of the programme's seconds")]
    [InlineData(3, 4, true)]
    [InlineData(1, 2, false)]
    public void TheLogoIsDrawnThroughMostOfTheProgramme(int drawn, int of, bool learned)
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not (>= 300 and < 360) && second % of < drawn, 3);

        Assert.Equal(learned, CornerLogo.Learn(outlines, [Pod], Whole) is not null);
    }

    [Theory(DisplayName = "BR-CD-012: a logo takes at least eight blocks")]
    [InlineData(4, 2, true)]
    [InlineData(7, 1, false)]
    public void TheLogoTakesEightBlocks(int columns, int rows, bool learned)
    {
        byte[] outlines = Drawn(Length, Rectangle(1, 10, 5, columns, rows), second => second is not (>= 300 and < 360), 4);

        Assert.Equal(learned, CornerLogo.Learn(outlines, [Pod], Whole) is not null);
    }

    [Fact(DisplayName = "BR-CD-012: what lies along the screen's own edge is no logo")]
    public void WhatLiesAlongTheScreensEdgeIsNoLogo()
        => Assert.Null(CornerLogo.Learn(Drawn(Length, [.. Rectangle(1, 0, 0, 29, 1), .. Rectangle(1, 29, 0, 1, 17)], second => second is not (>= 300 and < 360), 5), [Pod], Whole));

    [Fact(DisplayName = "BR-CD-012: with fewer than 20 seconds of adverts to look in, what stays in a corner is taken for the logo")]
    public void TooFewAdvertSecondsTellNothing()
    {
        byte[] outlines = Drawn(Length, TopRight, _ => true, 6);

        Assert.NotNull(CornerLogo.Learn(outlines, [], Whole));
        Assert.NotNull(CornerLogo.Learn(outlines, [Stretch(300, 321)], Whole));
        Assert.Null(CornerLogo.Learn(outlines, [Stretch(300, 322)], Whole));
    }

    [Theory(DisplayName = "BR-CD-012: a second shows the logo when most of its blocks are drawn, however few are missing over a bright picture, and not when a picture draws some of them")]
    [InlineData(12, true)]
    [InlineData(10, true)]
    [InlineData(5, false)]
    [InlineData(0, false)]
    public void ASecondShowsTheLogoWhenMostOfItIsDrawn(int drawn, bool shown)
    {
        CornerLogo logo = CornerLogo.Learn(Drawn(Length, TopRight, second => second is not (>= 300 and < 360), 7), [Pod], Whole)!;

        Assert.Equal(12, TopRight.Length);
        Assert.Equal([shown], logo.Read(Drawn(1, [.. TopRight.Take(drawn)], _ => true, 8)).Shown);
    }

    [Fact(DisplayName = "BR-CD-012: a picture that fills the corner with outlines does not show the logo in the middle of it")]
    public void ACornerFullOfOutlinesDoesNotShowTheLogo()
    {
        CornerLogo logo = CornerLogo.Learn(Drawn(Length, Rectangle(1, 12, 7, 4, 3), second => second is not (>= 300 and < 360), 9), [Pod], Whole)!;

        Assert.Equal([false], logo.Read(Drawn(1, Rectangle(1, 0, 0, 30, 17), _ => true, 10)).Shown);
    }

    [Fact(DisplayName = "BR-CD-012: a recording with no second outside its adverts, or no corner read, has no logo, and corners cut short are refused")]
    public void WithoutAProgrammeThereIsNoLogo()
    {
        Assert.Null(CornerLogo.Learn([], [], Whole));
        Assert.Null(CornerLogo.Learn(Drawn(60, TopRight, _ => true, 11), [Stretch(0, 60)], Whole));
        Assert.Null(CornerLogo.Learn(new byte[60 * CornerOutline.Bytes], [], Whole));
        Assert.Throws<ArgumentException>(() => CornerLogo.Learn(new byte[CornerOutline.Bytes + 1], [], Whole));
    }

    [Fact(DisplayName = "BR-CD-012: only the seconds of the programme itself are looked at, so what the programmes before and after it draw neither hides its logo nor passes for it")]
    public void TheLogoIsLookedForInTheProgrammeAlone()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is >= 200 and < 400, 12);

        Assert.Null(CornerLogo.Learn(outlines, [], Whole));
        Assert.Equal(TopRight.Order(), CornerLogo.Learn(outlines, [], Stretch(200, 400))!.Blocks.Order());
        Assert.Null(CornerLogo.Learn(outlines, [], Stretch(400, 600)));
        Assert.Null(CornerLogo.Learn(outlines, [], Stretch(-60, 0)));
    }

    private static AdvertStretch Stretch(double starts, double ends) => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));
}

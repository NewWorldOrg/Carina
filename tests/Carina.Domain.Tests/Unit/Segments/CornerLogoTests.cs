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

    [Fact(DisplayName = "BR-CD-012: what stays in a corner through more than a minute of adverts too is no logo")]
    public void WhatStaysThroughTheAdvertsIsNoLogo()
    {
        byte[] outlines = Drawn(Length, TopRight, _ => true, 2);

        Assert.Null(CornerLogo.Learn(outlines, [Stretch(300, 360.6)], Whole));
        Assert.Null(CornerLogo.Learn(outlines, [Stretch(100, 130), Stretch(300, 331)], Whole));
    }

    [Theory(DisplayName = "BR-CD-012: what an advert draws at the logo's place for a part of its time keeps no logo from being learned, as long as the programme draws there in 30 more of every 100 seconds")]
    [InlineData(13, true)]
    [InlineData(14, false)]
    public void TheLogoIsDrawnMoreOftenInTheProgrammeThanInAdverts(int drawnOfTwenty, bool learned)
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not (>= 300 and < 360) || second % 20 < drawnOfTwenty, 25);

        Assert.Equal(learned, CornerLogo.Learn(outlines, [Pod], Whole) is not null);
    }

    [Fact(DisplayName = "BR-CD-012: what may be adverts counts neither as the programme nor as adverts, so the logo is learned though it is gone from much of what no rule has decided")]
    public void WhatMayBeAdvertsIsNotCounted()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not ((>= 60 and < 180) or (>= 300 and < 360) or (>= 420 and < 540)), 26);

        Assert.Null(CornerLogo.Learn(outlines, [Pod], Whole));
        Assert.Equal(TopRight.Order(), CornerLogo.Learn(outlines, [Pod], [Pod], [Stretch(60, 180), Stretch(420, 540)], Whole)!.Blocks.Order());
    }

    [Theory(DisplayName = "BR-CD-012: what may be adverts counts as the programme all the same when less than half of the programme would be left without it")]
    [InlineData(268, false)]
    [InlineData(269, true)]
    public void AtLeastHalfOfTheProgrammeIsLookedAt(double maybeUntil, bool learned)
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is < 300 or (>= 360 and < 420), 27);

        Assert.Equal(learned, CornerLogo.Learn(outlines, [Pod], [Pod], [Stretch(0, maybeUntil)], Whole) is not null);
    }

    [Fact(DisplayName = "BR-CD-012: a stretch of a minute or less that shows in the corner what the rest of the programme shows is no advert to learn from, so what stays through it is the logo, whether it is the only one found by its length or lies among adverts")]
    public void AStretchThatShowsWhatTheProgrammeShowsIsNoAdvertToLearnFrom()
    {
        byte[] throughout = Drawn(Length, TopRight, _ => true, 2);
        byte[] among = Drawn(Length, TopRight, second => second is not (>= 300 and < 420), 13);

        Assert.Equal(TopRight.Order(), CornerLogo.Learn(throughout, [Pod], Whole)!.Blocks.Order());
        Assert.Equal(TopRight.Order(), CornerLogo.Learn(throughout, [Stretch(300, 360.5)], Whole)!.Blocks.Order());
        Assert.Equal(TopRight.Order(), CornerLogo.Learn(among, [Stretch(100, 160), Stretch(300, 420)], Whole)!.Blocks.Order());
        Assert.False(CornerLogo.Learn(among, [Stretch(100, 160), Stretch(300, 420)], Whole)!.Read(among).Shown[350]);
    }

    [Fact(DisplayName = "BR-CD-012: when a run of adverts shows the corner too often as a whole, the parts of it between two silences are looked at one by one, and the one that shows what the programme shows is no advert to learn from")]
    public void APartOfARunThatShowsWhatTheProgrammeShowsIsNoAdvertToLearnFrom()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not (>= 300 and < 315), 15);

        Assert.Null(CornerLogo.Learn(outlines, [Pod], Whole));
        Assert.Null(CornerLogo.Learn(outlines, [Pod], [Pod], [], Whole));
        Assert.Equal(TopRight.Order(), CornerLogo.Learn(outlines, [Pod], Quarters(300), [], Whole)!.Blocks.Order());
    }

    [Fact(DisplayName = "BR-CD-012: a run that shows what the programme shows as a whole is no advert to learn from, though the corner cannot be read for a moment in some parts of it")]
    public void ARunThatShowsWhatTheProgrammeShowsAsAWholeIsNoAdvertToLearnFrom()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not ((>= 335 and < 338) or (>= 350 and < 353)), 23);

        Assert.Equal(TopRight.Order(), CornerLogo.Learn(outlines, [Stretch(300, 360)], Quarters(300), [], Whole)!.Blocks.Order());
    }

    [Fact(DisplayName = "BR-CD-012: the parts of a run that show what the programme shows take no room from a whole one, when the logo is learned from the rest of the run")]
    public void APartOfARunTakesNoRoomFromAWholeOne()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not (>= 415 and < 475), 24);

        Assert.Equal(TopRight.Order(), CornerLogo.Learn(outlines, [Stretch(300, 360), Stretch(400, 475)], [Stretch(300, 360), Stretch(400, 415), .. Quarters(415)], [], Whole)!.Blocks.Order());
    }

    [Fact(DisplayName = "BR-CD-012: no more than a minute is taken out of the adverts, however many parts of them show what the programme shows")]
    public void NoMoreThanAMinuteIsTakenOutOfTheAdverts()
    {
        byte[] outlines = Drawn(Length, TopRight, second => second is not (>= 300 and < 330), 16);

        Assert.NotNull(CornerLogo.Learn(outlines, [Stretch(300, 390)], [Stretch(300, 330), Stretch(330, 360), Stretch(360, 390)], [], Whole));
        Assert.Null(CornerLogo.Learn(outlines, [Stretch(300, 405)], [Stretch(300, 330), Stretch(330, 360), Stretch(360, 390), Stretch(390, 405)], [], Whole));
    }

    [Fact(DisplayName = "BR-CD-012: what is drawn in part of an advert only leaves that advert one, and no logo is learned from a recording whose corner shows it as much there as in the programme")]
    public void WhatIsDrawnInPartOfAnAdvertLeavesItOne()
        => Assert.Null(CornerLogo.Learn(Drawn(Length, TopRight, second => second is not (>= 345 and < 360), 14), [Pod], Whole));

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

    [Fact(DisplayName = "BR-CD-012: what the programme writes beside the station's mark and takes away again is left out of the logo, so the logo is still seen, and stays as usual, while the writing is gone")]
    public void WhatComesAndGoesBesideTheLogoIsLeftOutOfIt()
    {
        byte[] outlines = Over(
            Drawn(Length, TopRight, second => second is not (>= 300 and < 360), 17),
            Drawn(Length, Rectangle(1, 10, 1, 8, 3), second => second is not (>= 300 and < 360) && second % 100 < 70, 18));

        CornerLogo logo = CornerLogo.Learn(outlines, [Pod], Whole)!;
        LogoSeconds seconds = logo.Read(outlines);

        Assert.Equal(TopRight.Order(), logo.Blocks.Order());
        Assert.True(seconds.StaysAsUsual(TimeSpan.FromSeconds(175), TimeSpan.FromSeconds(190)));
        Assert.False(seconds.IsGone(TimeSpan.FromSeconds(175), TimeSpan.FromSeconds(190)));
        Assert.False(seconds.StaysAsUsual(TimeSpan.FromSeconds(315), TimeSpan.FromSeconds(330)));
    }

    [Theory(DisplayName = "BR-CD-012: a block belongs to the logo when it is drawn no more than 15 points less often than the eighth steadiest one")]
    [InlineData(17, true)]
    [InlineData(16, false)]
    public void ABlockOfTheLogoIsDrawnAboutAsOftenAsTheSteadiest(int drawnOfTwenty, bool belongs)
    {
        int[] beside = Rectangle(1, 10, 1, 8, 3);
        byte[] outlines = Over(
            Drawn(Length, TopRight, second => second is not (>= 300 and < 360), 19),
            Drawn(Length, beside, second => second is not (>= 300 and < 360) && second % 20 < drawnOfTwenty, 20));

        Assert.Equal((belongs ? TopRight.Concat(beside) : TopRight).Order(), CornerLogo.Learn(outlines, [Pod], Whole)!.Blocks.Order());
    }

    [Theory(DisplayName = "BR-CD-012: a logo keeps eight blocks at least, so when fewer than eight are steady, what comes and goes beside them belongs to it")]
    [InlineData(4, 2, false)]
    [InlineData(7, 1, true)]
    public void ALogoKeepsEightBlocks(int columns, int rows, bool belongs)
    {
        int[] steady = Rectangle(1, 20, 5, columns, rows);
        int[] beside = Rectangle(1, 10, 1, 8, 3);
        byte[] outlines = Over(
            Drawn(Length, steady, second => second is not (>= 300 and < 360), 21),
            Drawn(Length, beside, second => second is not (>= 300 and < 360) && second % 10 < 7, 22));

        Assert.Equal((belongs ? steady.Concat(beside) : steady).Order(), CornerLogo.Learn(outlines, [Pod], Whole)!.Blocks.Order());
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
        Assert.Null(CornerLogo.Learn(Drawn(Length, TopRight, second => second is not (>= 300 and < 305), 6), [Stretch(300, 322)], Whole));
    }

    [Theory(DisplayName = "BR-CD-012: a logo tells adverts from the programme when it was compared with at least 20 seconds of adverts")]
    [InlineData(321, false)]
    [InlineData(322, true)]
    public void ALogoComparedWithAdvertsTellsThem(double advertUntil, bool tells)
        => Assert.Equal(tells, CornerLogo.Learn(Drawn(Length, TopRight, second => second is not (>= 300 and < 360), 28), [Stretch(300, advertUntil)], Whole)!.TellsAdverts);

    [Theory(DisplayName = "BR-CD-012: a logo that is read in less than six tenths of the programme's seconds tells no adverts from the programme")]
    [InlineData(12, true)]
    [InlineData(11, false)]
    public void ALogoSeldomReadInTheProgrammeTellsNoAdverts(int wholeOfTwenty, bool tells)
    {
        IEnumerable<byte[]> quarters = Enumerable.Range(0, 4).Select(quarter => Drawn(
            Length,
            [.. TopRight.Where((_, block) => block % 4 == quarter)],
            second => second is not (>= 300 and < 360) && (second % 20 < wholeOfTwenty || second % 4 == quarter || second >= 480),
            29 + quarter));

        Assert.Equal(tells, CornerLogo.Learn(quarters.Aggregate(Over), [Pod], Stretch(0, 480))!.TellsAdverts);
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

    private static byte[] Over(byte[] one, byte[] other) => [.. one.Zip(other, (first, second) => (byte)(first | second))];

    private static AdvertStretch[] Quarters(double starts) => [.. Enumerable.Range(0, 4).Select(at => Stretch(starts + (at * 15), starts + ((at + 1) * 15)))];

    private static AdvertStretch Stretch(double starts, double ends) => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));
}

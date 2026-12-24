using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ViewerSeeksTests
{
    private static readonly DateTime Evening = new(2026, 10, 26, 12, 0, 0, DateTimeKind.Utc);

    [Theory(DisplayName = "BR-CV-004: the ends of a seek are read as reaching eight seconds either way by the bar and the keys, ten by steps and two by the chapter button")]
    [InlineData(SeekMeans.Bar, 8)]
    [InlineData(SeekMeans.Key, 8)]
    [InlineData(SeekMeans.Step, 10)]
    [InlineData(SeekMeans.Chapter, 2)]
    public void EachMeansReachesItsOwnWay(SeekMeans means, double seconds)
        => Assert.Equal(TimeSpan.FromSeconds(seconds), ViewerSeeks.Reach(means));

    [Fact(DisplayName = "BR-CV-004: a seek made by no known means has no reach")]
    public void NoOtherMeansReaches() => Assert.Throws<ArgumentOutOfRangeException>(() => ViewerSeeks.Reach((SeekMeans)9));

    [Fact(DisplayName = "BR-CV-004: the seeks forward are kept in the order they were made, and coming back is no seek of its own")]
    public void SeeksForwardAreKeptInOrder()
    {
        ViewerSeek first = Forward(0, SeekMeans.Bar, 600, 690);
        ViewerSeek second = Forward(60, SeekMeans.Key, 900, 990);

        Assert.Equal([first, second], ViewerSeeks.Kept([Back(90, 1500, 1400), second, first]));
        Assert.Empty(ViewerSeeks.Kept([]));
        Assert.Throws<ArgumentNullException>(() => ViewerSeeks.Kept(null!));
    }

    [Theory(DisplayName = "BR-CV-004: a seek the viewer came back into further than its means reaches back from where it landed is not kept, and one brought back within that reach, or to before it began, is")]
    [InlineData(SeekMeans.Bar, 682, true)]
    [InlineData(SeekMeans.Bar, 681.9, false)]
    [InlineData(SeekMeans.Step, 680, true)]
    [InlineData(SeekMeans.Step, 679.9, false)]
    [InlineData(SeekMeans.Chapter, 688, true)]
    [InlineData(SeekMeans.Chapter, 687.9, false)]
    [InlineData(SeekMeans.Bar, 600, false)]
    [InlineData(SeekMeans.Bar, 599.9, true)]
    public void ASeekCameBackFromIsNotKept(SeekMeans means, double landed, bool kept)
        => Assert.Equal(kept ? 1 : 0, ViewerSeeks.Kept([Forward(0, means, 600, 690), Back(20, 700, landed)]).Count);

    [Fact(DisplayName = "BR-CV-004: coming back undoes the last seek before it that passed where it landed, each seek once, and none made after it")]
    public void ComingBackUndoesTheLastSeek()
    {
        ViewerSeek first = Forward(0, SeekMeans.Bar, 600, 690);
        ViewerSeek again = Forward(60, SeekMeans.Bar, 600, 690);
        ViewerSeek elsewhere = Forward(90, SeekMeans.Bar, 900, 990);
        ViewerSeek later = Forward(300, SeekMeans.Bar, 600, 690);

        Assert.Equal([first, elsewhere, later], ViewerSeeks.Kept([first, again, elsewhere, Back(120, 1000, 640), later]));
        Assert.Equal([elsewhere, later], ViewerSeeks.Kept([first, again, elsewhere, Back(120, 1000, 640), Back(130, 700, 640), later]));
    }

    [Fact(DisplayName = "BR-CV-004: a later seek that landed short of where the viewer came back to leaves the one that passed it to be undone")]
    public void ASeekThatLandedShortIsNotTheOneUndone()
    {
        ViewerSeek passed = Forward(0, SeekMeans.Bar, 600, 900);
        ViewerSeek shortOfIt = Forward(60, SeekMeans.Bar, 610, 700);

        Assert.Equal([shortOfIt], ViewerSeeks.Kept([passed, shortOfIt, Back(120, 1000, 800)]));
    }

    private static ViewerSeek Forward(double after, SeekMeans means, double from, double to)
        => new(Evening.AddSeconds(after), SeekAction.Forward, means, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));

    private static ViewerSeek Back(double after, double from, double to)
        => new(Evening.AddSeconds(after), SeekAction.Returned, SeekMeans.Bar, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));
}

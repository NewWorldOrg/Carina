using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class FilmLightTests
{
    private static readonly PlacedFrame[] Frames = [.. Enumerable.Range(1, 5).Select(at => new PlacedFrame(TimeSpan.FromSeconds(at), new FrameLight((byte)(at * 10), 0)))];

    [Theory(DisplayName = "BR-CD-022: light moves in a stretch when it lies 2 levels or more from its middle, as a root mean square, or another number asked for")]
    [InlineData(2, FilmLight.LeastMoved, true)]
    [InlineData(1.9, FilmLight.LeastMoved, false)]
    [InlineData(1, 1, true)]
    [InlineData(0.9, 1, false)]
    public void LightMovesFromSoManyLevels(double off, float least, bool moves)
    {
        float spread = (float)(off * off * 25);

        Assert.Equal(moves, FilmLight.Moves(spread, 25, least));
        Assert.Equal(moves ? FilmLikeness.Alike : FilmLikeness.Untold, FilmLight.Compared(spread, spread, spread, 25, least));
    }

    [Theory(DisplayName = "BR-CD-022: two stretches move alike from a correlation of 0.8")]
    [InlineData(0.8, FilmLikeness.Alike)]
    [InlineData(0.79, FilmLikeness.Unlike)]
    [InlineData(-1, FilmLikeness.Unlike)]
    public void TheyMoveAlikeFromACorrelation(double correlation, FilmLikeness found)
        => Assert.Equal(found, FilmLight.Compared((float)(correlation * 1000), 1000, 1000, 25));

    [Fact(DisplayName = "BR-CD-022: a stretch that moves in one recording and stands still in the other is not alike")]
    public void StandingStillInOneAloneIsNotAlike()
    {
        Assert.Equal(FilmLikeness.Unlike, FilmLight.Compared(0, 1000, 0, 25));
        Assert.Equal(FilmLikeness.Unlike, FilmLight.Compared(0, 0, 1000, 25));
    }

    [Theory(DisplayName = "BR-CD-022: the light at a moment is that of the last picture shown by then, and none before the first")]
    [InlineData(0, 0.5, new[] { 0f, 0, 10, 10, 20 })]
    [InlineData(3, 1, new[] { 30f, 40, 50, 50, 50 })]
    [InlineData(9, 1, new[] { 50f, 50, 50, 50, 50 })]
    public void TheLightIsThatOfTheLastPicture(double from, double step, float[] light)
        => Assert.Equal(light, FilmLight.Sampled(Frames, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(step), 5));

    [Theory(DisplayName = "BR-CD-022: the first picture after a moment is found among those kept in order")]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2.5, 2)]
    [InlineData(5, 5)]
    [InlineData(9, 5)]
    public void TheFirstPictureAfterAMomentIsFound(double at, int first) => Assert.Equal(first, FilmLight.FirstAfter(Frames, TimeSpan.FromSeconds(at)));

    [Theory(DisplayName = "BR-CD-022: a part of a recording ends where its pictures do, and holds nothing where there are none")]
    [InlineData(2.5, 4.5, 2.5, 4.5)]
    [InlineData(-5, 3, 1, 3)]
    [InlineData(2, 60, 2, 5)]
    [InlineData(5, 60, 0, 0)]
    [InlineData(-5, 1, 0, 0)]
    [InlineData(4, 3, 0, 0)]
    public void APartEndsWhereThePicturesDo(double from, double to, double starts, double ends)
    {
        FilmTrack part = FilmTrack.Of(Frames, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));

        Assert.Equal((TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends)), (part.From, part.To));
        Assert.Equal(FilmLight.Sampled(ends > 0 ? Frames : [], part.From, TimeSpan.FromSeconds(0.5), (int)((ends - starts) * 2)), part.Sampled(TimeSpan.FromSeconds(0.5)));
    }
}

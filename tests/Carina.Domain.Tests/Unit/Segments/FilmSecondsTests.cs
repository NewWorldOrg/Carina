using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class FilmSecondsTests
{
    private const int Seconds = 30;

    [Theory(DisplayName = "BR-CD-022: a cut after the last whole second both recordings have is passed over, wherever the film lies")]
    [InlineData(0, 12)]
    [InlineData(10, 25)]
    [InlineData(18, 30)]
    [InlineData(27, 30)]
    public void ACutAfterTheLastSecondIsPassedOver(int starts, int ends)
        => Assert.Equal((starts * FilmSeconds.InASecond, ends * FilmSeconds.InASecond), EdgesOf(starts, ends, (Seconds * FilmSeconds.InASecond) + 5));

    [Theory(DisplayName = "BR-CD-022: story pictures standing still beside a film are none of it, whichever recording cuts a sample earlier")]
    [InlineData(210, 210, new[] { 210 }, 210, 500)]
    [InlineData(210, 209, new[] { 210 }, 210, 500)]
    [InlineData(210, 211, new[] { 210 }, 210, 500)]
    [InlineData(490, 490, new[] { 490 }, 200, 490)]
    [InlineData(490, 489, new[] { 490 }, 200, 490)]
    [InlineData(490, 491, new[] { 490 }, 200, 490)]
    public void PicturesStandingStillBesideAFilmAreNoneOfIt(int cutHere, int cutThere, int[] cuts, int starts, int ends)
    {
        float[] here = Film(0);
        float[] there = Film(1);

        Array.Copy(here, 200, there, 200, 300);
        StandStill(here, cutHere);
        StandStill(there, cutThere);

        Assert.Equal((starts, ends), EdgesOf(here, there, cuts));

        static void StandStill(float[] light, int cut) => Array.Fill(light, 90, cut < 300 ? 140 : cut, cut < 300 ? cut - 140 : 560 - cut);
    }

    [Theory(DisplayName = "BR-CD-022: a film starts and ends at the outermost cut of both that lies near its edge, up to a second outside")]
    [InlineData(new[] { 200, 500 }, 200, 500)]
    [InlineData(new[] { 181, 519 }, 181, 519)]
    [InlineData(new[] { 179, 521 }, 200, 500)]
    [InlineData(new[] { 190, 200, 500, 510 }, 190, 510)]
    [InlineData(new[] { 300, 400 }, 200, 500)]
    public void TheOutermostCutNearTheEdgeTellsIt(int[] cuts, int starts, int ends) => Assert.Equal((starts, ends), EdgesOf(10, 25, cuts));

    private static (int First, int End) EdgesOf(int starts, int ends, params int[] cuts)
    {
        float[] here = Film(0);
        float[] there = Film(1);

        Array.Copy(here, starts * FilmSeconds.InASecond, there, starts * FilmSeconds.InASecond, (ends - starts) * FilmSeconds.InASecond);

        return EdgesOf(here, there, cuts);
    }

    private static (int First, int End) EdgesOf(float[] here, float[] there, int[] cuts)
    {
        (int first, int end, _, _) = Assert.Single(FilmSeconds.Of(here, there, cuts, 0, _ => false).Films());

        return (first, end);
    }

    private static float[] Film(int film) => [.. Enumerable.Range(0, Seconds * FilmSeconds.InASecond).Select(at => (film * 100f) + SyntheticFilm.BrightnessAt((FilmSeconds.Step * at).TotalSeconds, film))];
}

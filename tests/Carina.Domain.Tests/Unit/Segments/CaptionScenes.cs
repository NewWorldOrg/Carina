using Carina.Domain.Programmes;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

internal static class CaptionScenes
{
    public const CaptionLineKind Nothing = CaptionLineKind.Nothing;

    public const CaptionLineKind Words = CaptionLineKind.Words;

    public const CaptionLineKind Marks = CaptionLineKind.SongMark;

    public static SegmentContext Documentary(double starts = ThemeScenes.ProgrammeStarts, double ends = ThemeScenes.ProgrammeEnds)
        => ThemeScenes.Context(starts: starts, ends: ends, genres: [new ProgrammeGenre(8, 0)]);

    public static SyntheticReadings WithoutTheLogo(this SyntheticReadings readings, Func<int, bool> gone)
        => readings.Corners(SyntheticCorners.Drawn((int)ThemeScenes.Length, SyntheticCorners.TopRight, second => !gone(second), 1));

    public static SyntheticReadings Filmed(this SyntheticReadings readings, params (double From, double To)[] films)
    {
        foreach ((double from, double to) in films)
        {
            readings.Changing(from, 90).Changing(to, 90);
        }

        return readings.WithoutTheLogo(second => films.Any(film => second >= film.From && second < film.To));
    }

    public static SyntheticReadings Singing(this SyntheticReadings readings, params (double From, double To)[] songs)
        => readings.Saying([(0, Nothing), .. songs.SelectMany(song => new[] { (song.From, Marks), (song.To, Nothing) })]);

    public static SyntheticReadings Sung(params (double From, double To)[] films) => ThemeScenes.Readings.Filmed(films).Singing(films);
}

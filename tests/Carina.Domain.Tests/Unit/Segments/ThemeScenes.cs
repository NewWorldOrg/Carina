using Carina.Domain.Programmes;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

internal static class ThemeScenes
{
    public const double Length = 1800;

    public const double ProgrammeStarts = 10;

    public const double ProgrammeEnds = 1790;

    public const int FramesASecond = 20;

    public const int AnotherFilm = 1;

    private const double Changed = 0.9;

    public static ProgrammeGenre Anime { get; } = new(7, 0);

    public static SyntheticReadings Readings => new(Length, framesASecond: FramesASecond);

    public static SyntheticReadings Seen(this SyntheticReadings readings, params double[] at)
    {
        foreach (double second in at)
        {
            readings.QuietAround(second, 0.4, SyntheticReadings.Hushed).Cut(second, Changed);
        }

        return readings;
    }

    public static SyntheticReadings Hushed(this SyntheticReadings readings, double at, double length)
        => readings.QuietAround(at, length, SyntheticReadings.Hushed).Cut(at, Changed);

    public static SyntheticReadings Sponsored(this SyntheticReadings readings, double from)
        => readings.Still(from, from + 10).Cut(from, Changed).Cut(from + 5, Changed).Cut(from + 10, Changed);

    public static SyntheticReadings Silent(this SyntheticReadings readings, params double[] at)
    {
        foreach (double second in at)
        {
            readings.QuietAround(second);
        }

        return readings;
    }

    public static CatalogHeard Song(double starts, double ends, SegmentKind? kind = SegmentKind.Opening)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), kind, 0.8);

    public static CatalogHeard Advert(double starts, double ends)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), SegmentKind.Break, 0.9);

    public static SegmentContext Context(
        IReadOnlyList<CatalogHeard>? catalog = null,
        double? starts = ProgrammeStarts,
        double? ends = ProgrammeEnds,
        IReadOnlyList<ProgrammeGenre>? genres = null)
        => new(
            starts is { } from ? TimeSpan.FromSeconds(from) : null,
            ends is { } to ? TimeSpan.FromSeconds(to) : null,
            genres ?? [Anime],
            catalog ?? []);

    public static SegmentContext ShownElsewhere(this SegmentContext context, params (double From, double To)[] films) => context with { Others = [AnotherEpisode(films)] };

    public static OtherEpisode AnotherEpisode(params (double From, double To)[] films)
        => Recorded(films.Aggregate(Readings.Showing(0, Length, AnotherFilm), (readings, film) => readings.ShowingAsHere(film.From, film.To)));

    public static OtherEpisode Recorded(SyntheticReadings readings, double starts = ProgrammeStarts, double ends = ProgrammeEnds)
    {
        SegmentEvidence evidence = readings.Evidence();

        return new OtherEpisode(evidence.Frames.ToArray(), evidence.Fingerprints.ToArray(), evidence.Gaps, new ProgrammeSpan(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends)));
    }

    public static SyntheticReadings ShowingAsHere(this SyntheticReadings readings, double from, double to, double later = 0)
        => readings.Showing(Math.Max(0, from) + later, Math.Min(Length, to) + later, 0, Math.Max(0, from));

    public static IReadOnlyList<ThemePlace> Around(SyntheticReadings readings, SegmentContext context, Func<SegmentEvidence, ThemeSurroundings, IReadOnlyList<ThemePlace>> find)
    {
        SegmentEvidence evidence = readings.Evidence();

        return find(evidence, Surroundings(evidence, context));
    }

    public static ThemeSurroundings Surroundings(SegmentEvidence evidence, SegmentContext context)
    {
        IReadOnlyList<BoundaryCandidate> candidates = BoundaryCandidates.Find(evidence, context);

        return ThemeSurroundings.Of(evidence, context, candidates, AdvertRules.Of(candidates, evidence, context));
    }

    public static (SegmentKind Kind, double Starts, double Ends)[] Told(IReadOnlyList<ThemePlace> places)
        => [.. places.Select(place => (place.Kind, Math.Round(place.Starts.TotalSeconds, 3), Math.Round(place.Ends.TotalSeconds, 3)))];
}

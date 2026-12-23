namespace Carina.Domain.Segments;

public static class ThemesBySong
{
    public const double QuietDbfs = BoundaryCandidates.EditedDbfs;

    public static readonly TimeSpan LongestCall = TimeSpan.FromSeconds(12);

    public static readonly TimeSpan JoinedWithin = TimeSpan.FromSeconds(0.3);

    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(59);

    public static readonly TimeSpan BeforeTheSong = TimeSpan.FromSeconds(1.5);

    public static readonly TimeSpan AfterTheSong = TimeSpan.FromSeconds(2.5);

    public static readonly TimeSpan ApartFromACut = TimeSpan.FromSeconds(0.5);

    private static readonly SegmentKind[] Themes = [SegmentKind.Opening, SegmentKind.Ending];

    public static TimeSpan Longest => CatalogKinds.ThemeLongest;

    public static TimeSpan ShortestQuiet => BoundaryCandidates.ShortestQuiet;

    public static TimeSpan LongestQuiet => AdvertsByLength.LongestCut;

    public static IReadOnlyList<ThemePlace> Find(SegmentEvidence evidence, IReadOnlyList<CatalogHeard> catalog, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(around);

        TimeSpan[] silences = Silences(evidence, around.Cuts);

        return [.. Parts(catalog).Select(song => Placed(song, silences, evidence, around)).OfType<ThemePlace>()];
    }

    public static IReadOnlyList<ThemePlace> Parts(IReadOnlyList<CatalogHeard> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return [.. Themes.SelectMany(kind => PartsOf(kind, catalog))];
    }

    private static TimeSpan[] Silences(SegmentEvidence evidence, IReadOnlyList<AdvertCut> cuts)
    {
        IEnumerable<TimeSpan> quiets = evidence
            .Quiets(QuietDbfs, ShortestQuiet, LongestQuiet)
            .Where(quiet => !cuts.Any(cut => IsTheSameSilence(quiet, cut)))
            .Select(quiet => quiet.Middle);

        return [.. cuts.Select(cut => cut.At).Concat(quiets).Order()];
    }

    private static bool IsTheSameSilence(QuietStretch quiet, AdvertCut cut)
        => (quiet.From < cut.Ends && quiet.To > cut.Starts) || (cut.At - quiet.Middle).Duration() <= ApartFromACut;

    private static List<ThemePlace> PartsOf(SegmentKind kind, IReadOnlyList<CatalogHeard> catalog)
    {
        List<ThemePlace> songs = [];

        foreach (CatalogHeard heard in catalog.Where(heard => heard.Kind == kind && heard.Ends - heard.Starts > LongestCall).OrderBy(heard => heard.Starts))
        {
            if (songs.Count > 0 && heard.Starts - songs[^1].Ends <= JoinedWithin)
            {
                songs[^1] = new ThemePlace(kind, songs[^1].Starts, heard.Ends > songs[^1].Ends ? heard.Ends : songs[^1].Ends);
                continue;
            }

            songs.Add(new ThemePlace(kind, heard.Starts, heard.Ends));
        }

        return songs;
    }

    private static ThemePlace? Placed(ThemePlace song, TimeSpan[] silences, SegmentEvidence evidence, ThemeSurroundings around)
    {
        TimeSpan head = silences.LastOrDefault(at => at >= song.Starts - BeforeTheSong && at <= song.Starts, song.Starts);
        TimeSpan tail = silences.FirstOrDefault(at => at >= song.Ends && at <= song.Ends + AfterTheSong, song.Ends);
        TimeSpan[] marks = [head, .. silences.Where(at => at > head && at < tail), tail];
        (TimeSpan starts, TimeSpan ends) = marks.Zip(marks.Skip(1)).MaxBy(stretch => stretch.Second - stretch.First);
        ThemePlace place = new(song.Kind, starts, SponsorPictures.Before(evidence, ends) ?? ends) { SlotEnds = ends };

        return place.Ends - starts >= Shortest && place.Ends - starts <= Longest && around.ThemeAt(starts, ends) == song.Kind && !around.ReachesIntoAdverts(place) ? place : null;
    }
}

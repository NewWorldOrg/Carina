namespace Carina.Domain.Segments;

public sealed record CaptionedSong(TimeSpan Starts, TimeSpan Ends, SoundSpan Unspoken, IReadOnlyList<SoundSpan> Unsung);

public sealed class CaptionedSongs
{
    private readonly Line[] lines;

    private readonly SongEdges edges;

    private readonly IReadOnlyList<AdvertStretch> adverts;

    private CaptionedSongs(SegmentEvidence evidence, SongEdges edges, IReadOnlyList<AdvertStretch> adverts)
    {
        CaptionLineStart[] starts = evidence.CaptionLines.ToArray();

        lines = [.. starts.Zip(starts.Skip(1).Select(line => line.At).Append(evidence.Length), (line, ends) => new Line(line.At, ends, line.Kind))];
        this.edges = edges;
        this.adverts = adverts;
    }

    public static IReadOnlyList<CaptionedSong> Of(SegmentEvidence evidence, LogoSeconds logo, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(logo);
        ArgumentNullException.ThrowIfNull(around);

        return new CaptionedSongs(evidence, new SongEdges(evidence, logo, around), around.Stretches).All();
    }

    private CaptionedSong[] All()
    {
        List<CaptionedSong?> songs = [];
        int next = 0;

        while (next < lines.Length)
        {
            int first = next;

            next++;

            if (IsASong(first))
            {
                (CaptionedSong? song, next) = Followed(first);
                songs.Add(song);
            }
        }

        return [.. songs.OfType<CaptionedSong>()];
    }

    private (CaptionedSong? Song, int Next) Followed(int first)
    {
        TimeSpan starts = lines[first].Starts;
        TimeSpan? wordsBefore = lines[..first].Where(line => line.HoldsWords).Select(line => (TimeSpan?)line.Ends).Max();
        List<SoundSpan> unsung = [];
        int last = first;

        while (true)
        {
            TimeSpan ends = UpToTheAdverts(starts, lines[last].Ends);
            int shown = NextShown(last + 1);
            TimeSpan? wordsAfter = lines.Skip(last + 1).Where(line => line.HoldsWords).Select(line => (TimeSpan?)line.Starts).FirstOrDefault();
            TimeSpan? songAfter = shown >= 0 && IsASong(shown) ? lines[shown].Starts : null;

            if ((songAfter <= ends ? null : edges.EndOf(starts, ends, wordsAfter, songAfter)) is { } end)
            {
                SoundSpan unspoken = new(SongEdges.UnspokenFrom(starts, wordsBefore), edges.UnspokenUntil(starts, ends, wordsAfter));
                CaptionedSong? song = edges.StartOf(starts, ends, wordsBefore) is { } start && start.At < end.At ? new(start.At, end.At, unspoken, unsung) : null;

                return (song, end.At < ends && end.Cue is SongEdgeCue.Logo ? NextFrom(first + 1, end.At - SongEdges.BesideTheLine) : last + 1);
            }

            if (songAfter - ends > SongEdges.BesideTheLine)
            {
                unsung.Add(new SoundSpan(ends, lines[shown].Starts));
            }

            last = shown;
        }
    }

    private bool IsASong(int line) => lines[line].IsASong && !adverts.Any(advert => IsBesideOrIn(advert, lines[line].Starts));

    private static bool IsBesideOrIn(AdvertStretch advert, TimeSpan at) => at >= advert.Starts - SongEdges.BesideTheLine && at < advert.Ends - SongEdges.BesideTheLine;

    private TimeSpan UpToTheAdverts(TimeSpan starts, TimeSpan ends)
        => adverts.Select(advert => advert.Starts).Where(at => at > starts && at < ends).Append(ends).Min();

    private int NextShown(int from) => Array.FindIndex(lines, from, line => line.Kind is not CaptionLineKind.Nothing);

    private int NextFrom(int from, TimeSpan at) => Array.FindIndex(lines, from, line => line.Starts >= at) is >= 0 and int next ? next : lines.Length;

    private readonly record struct Line(TimeSpan Starts, TimeSpan Ends, CaptionLineKind Kind)
    {
        public bool IsASong => Kind is CaptionLineKind.SongMark or CaptionLineKind.Lyrics;

        public bool HoldsWords => Kind is CaptionLineKind.Words or CaptionLineKind.SongMarkAndWords;
    }
}

namespace Carina.Domain.Segments;

public static class ThemeCandidates
{
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(55);

    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(130);

    public static readonly TimeSpan LongestQuietTold = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan BesideAnAdvert = TimeSpan.FromSeconds(1.5);

    public static IReadOnlyList<ThemeCandidate> Find(SegmentEvidence evidence, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(around);

        IReadOnlyList<QuietPlace> quiets = QuietPlace.In(evidence);
        (QuietPlace Head, QuietPlace Tail, ThemePlace Place)[] pairs = [.. quiets.SelectMany((head, at) => After(head, quiets.Skip(at + 1), around))];

        if (pairs.Length is 0)
        {
            return [];
        }

        ProgrammeSound sound = ProgrammeSound.Of(evidence, around);
        Dictionary<TimeSpan, TimeSpan?> sponsors = pairs.Select(pair => pair.Place.SlotEnds).Distinct().ToDictionary(ends => ends, ends => SponsorPictures.Before(evidence, ends));

        return
        [
            .. pairs.Select(pair => new ThemeCandidate(
                around.UpToTheEdgesBeside(pair.Place with { Ends = sponsors[pair.Place.SlotEnds] ?? pair.Place.Ends }),
                Clues(pair.Head, pair.Tail, sound, around))),
        ];
    }

    private static IEnumerable<(QuietPlace Head, QuietPlace Tail, ThemePlace Place)> After(QuietPlace head, IEnumerable<QuietPlace> later, ThemeSurroundings around)
    {
        foreach (QuietPlace tail in later.TakeWhile(tail => tail.At - head.At <= Longest).Where(tail => tail.At - head.At >= Shortest))
        {
            if (around.ThemeAt(head.At, tail.At) is { } kind && !around.MayHoldAdverts(head, tail) && new ThemePlace(kind, head.At, tail.At) is { } place && !around.ReachesIntoAdverts(place))
            {
                yield return (head, tail, place);
            }
        }
    }

    private static double[] Clues(QuietPlace head, QuietPlace tail, ProgrammeSound sound, ThemeSurroundings around)
    {
        TimeSpan from = head.Quiet.To;
        TimeSpan to = tail.Quiet.From;
        double[] clues = new double[Enum.GetValues<ThemeClue>().Length];

        clues[(int)ThemeClue.SoftShare] = sound.SoftShareIn(from, to);
        clues[(int)ThemeClue.Level] = sound.LevelIn(from, to);
        clues[(int)ThemeClue.Likeness] = sound.LikenessIn(from, to);
        clues[(int)ThemeClue.CaptionShare] = sound.CaptionShareIn(head.At, tail.At);
        clues[(int)ThemeClue.HeadChange] = head.PictureChanges ? 1 : 0;
        clues[(int)ThemeClue.TailChange] = tail.PictureChanges ? 1 : 0;
        clues[(int)ThemeClue.HeadLength] = LengthTold(head);
        clues[(int)ThemeClue.TailLength] = LengthTold(tail);
        clues[(int)ThemeClue.AfterAdvert] = around.AdvertsEndBeside(head.At, BesideAnAdvert) ? 1 : 0;
        clues[(int)ThemeClue.BeforeAdvert] = around.AdvertsStartBeside(tail.At, BesideAnAdvert) ? 1 : 0;
        clues[(int)ThemeClue.Unevenness] = sound.UnevennessIn(from, to);
        clues[(int)ThemeClue.HeadSilence] = head.IsSilent ? 1 : 0;

        return clues;
    }

    private static double LengthTold(QuietPlace place) => (place.Quiet.Length < LongestQuietTold ? place.Quiet.Length : LongestQuietTold).TotalSeconds;
}

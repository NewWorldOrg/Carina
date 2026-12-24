namespace Carina.Domain.Segments;

public sealed record QuietPlace(QuietStretch Quiet, TimeSpan At, bool PictureChanges, bool IsSilent)
{
    public const double Dbfs = ThemesByLength.QuietDbfs;

    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(0.1);

    public static TimeSpan Longest => AdvertsByLength.LongestCut;

    public static IReadOnlyList<QuietPlace> In(SegmentEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        PlacedFrame[] changes = [.. evidence.Frames.ToArray().Where(frame => frame.Light.Change >= ThemesByLength.LeastChange)];
        IReadOnlyList<QuietStretch> silences = evidence.Quiets(-SoundLoudness.DecibelsBelowFullScale(SoundLoudness.Silent), AdvertsByLength.CutFor, Longest);

        return [.. evidence.Quiets(Dbfs, Shortest, Longest).Select(quiet => Placed(quiet, changes, silences))];
    }

    private static QuietPlace Placed(QuietStretch quiet, PlacedFrame[] changes, IReadOnlyList<QuietStretch> silences)
    {
        TimeSpan from = quiet.From - ThemesByLength.BesideTheQuiet;
        TimeSpan to = quiet.To + ThemesByLength.BesideTheQuiet;
        PlacedFrame[] inside = [.. changes.Where(change => change.At >= from && change.At <= to)];

        return new QuietPlace(
            quiet,
            inside.Length is 0 ? quiet.Middle : inside.MaxBy(change => change.Light.Change).At,
            inside.Length > 0,
            silences.Any(silence => silence.From >= quiet.From && silence.To <= quiet.To));
    }
}

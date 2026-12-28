namespace Carina.Domain.Segments;

public static class EpisodeVoice
{
    public const double MostUnlike = 0.25;

    public const double Unrelated = 0.5;

    public const float LeastMoved = 2;

    public const int FewestSeconds = 2;

    public const int LongestPause = 3;

    public static readonly TimeSpan SoundBesidePictures = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static readonly int StepsEachWay = (int)(SoundBesidePictures / SegmentMatcher.Frame);

    public static IReadOnlyList<SoundSpan> In(SegmentEvidence evidence, ThemePlace theme, IReadOnlyList<EpisodeShowing> episodes)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(episodes);

        TimeSpan[] seconds = SecondsOf(theme);
        double?[][] unlike = [.. episodes.Select(showing => Unlike(evidence, showing, seconds))];

        return
        [
            .. Talks([.. Enumerable.Range(0, seconds.Length).Where(IsSpoken)])
                .Where(talk => talk.Count >= FewestSeconds)
                .Select(talk => new SoundSpan(seconds[talk[0]], seconds[talk[^1]] + Second)),
        ];

        bool IsSpoken(int second) => unlike.Select(episode => episode[second]).Min() > MostUnlike && Moves(evidence.Loudness, seconds[second]);
    }

    public static bool IsTheSameSound(SegmentEvidence evidence, ThemePlace theme, EpisodeShowing showing)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(showing);

        double?[] unlike = Unlike(evidence, showing, SecondsOf(theme));

        return unlike.Count(share => share <= MostUnlike) * 2 >= unlike.Length;
    }

    private static TimeSpan[] SecondsOf(ThemePlace theme)
        => [.. Enumerable.Range(0, (int)((theme.Ends - theme.Starts) / Second)).Select(second => theme.Starts + (Second * second))];

    private static List<List<int>> Talks(int[] spoken)
    {
        List<List<int>> talks = [];

        foreach (int second in spoken)
        {
            if (talks.Count is 0 || second - talks[^1][^1] > LongestPause + 1)
            {
                talks.Add([]);
            }

            talks[^1].Add(second);
        }

        return talks;
    }

    private static double?[] Unlike(SegmentEvidence evidence, EpisodeShowing showing, TimeSpan[] seconds)
    {
        int later = SegmentMatcher.FrameAt(showing.Film.Later);

        return Enumerable.Range(-StepsEachWay, (2 * StepsEachWay) + 1)
            .Select(step => seconds.Select(second => Unlike(evidence, showing.Episode, second, later + step)).ToArray())
            .MinBy(unlike => unlike.Sum(share => share ?? Unrelated))!;
    }

    private static double? Unlike(SegmentEvidence evidence, OtherEpisode other, TimeSpan from, int later)
    {
        int first = SegmentMatcher.FrameAt(from);
        int length = SegmentMatcher.FrameAt(from + Second) - first;

        if (first + later < 0
            || first + length > evidence.Fingerprints.Length
            || first + later + length > other.Fingerprints.Length
            || IsLost(evidence.Gaps, from)
            || IsLost(other.Gaps, from + (SegmentMatcher.Frame * later)))
        {
            return null;
        }

        ReadOnlySpan<uint> here = evidence.Fingerprints.Slice(first, length);
        ReadOnlySpan<uint> there = other.Fingerprints.Span.Slice(first + later, length);
        int unlike = 0;

        for (int frame = 0; frame < length; frame++)
        {
            unlike += SoundFingerprint.Disagreeing(here[frame], there[frame]);
        }

        return (double)unlike / (length * SoundFingerprint.Bits);
    }

    private static bool IsLost(IReadOnlyList<LearningDataGap> gaps, TimeSpan from) => gaps.Any(gap => gap.From < from + Second && gap.Until > from);

    private static bool Moves(ReadOnlySpan<byte> loudness, TimeSpan from)
    {
        int first = (int)Math.Round(from / SegmentEvidence.LoudnessStep);
        int length = (int)(Second / SegmentEvidence.LoudnessStep);

        if (first + length > loudness.Length)
        {
            return false;
        }

        float[] levels = [.. loudness.Slice(first, length).ToArray().Select(Level)];

        return FilmLight.Moves(FilmLight.Spread(levels, FilmLight.Mean(levels)), levels.Length, LeastMoved);

        static float Level(byte reading) => (float)Math.Max(-SoundLoudness.DecibelsBelowFullScale(reading), ThemesByLength.QuietDbfs);
    }
}

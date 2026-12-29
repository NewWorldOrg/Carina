namespace Carina.Domain.Segments;

public static class DyingSound
{
    public const double LeastFallen = 10;

    public const double MostRisen = 6;

    public static readonly TimeSpan Step = TimeSpan.FromSeconds(0.1);

    private static readonly int ReadingsInAStep = (int)(Step / SegmentEvidence.LoudnessStep);

    public static TimeSpan Until(SegmentEvidence evidence, TimeSpan starts, TimeSpan ends)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        ReadOnlySpan<byte> loudness = evidence.Loudness;
        int first = ReadingAt(starts);
        int end = ReadingAt(ends);

        if (end >= loudness.Length || first >= end)
        {
            return ends;
        }

        double fallen = LevelOf(loudness[first..end]) - LeastFallen;
        double quietest = double.MaxValue;

        int known = Math.Min(loudness.Length, FirstLostAfter(evidence, end));

        for (int at = end; at < known; at += ReadingsInAStep)
        {
            ReadOnlySpan<byte> step = loudness[at..Math.Min(at + ReadingsInAStep, known)];
            int louder = FirstAbove(step, Math.Min(fallen, Math.Max(quietest, BoundaryCandidates.SilenceDbfs) + MostRisen));

            if (louder >= 0)
            {
                return SegmentEvidence.LoudnessStep * (at + louder);
            }

            quietest = Math.Min(quietest, LoudestOf(step));
        }

        return SegmentEvidence.LoudnessStep * known;
    }

    private static int FirstLostAfter(SegmentEvidence evidence, int end)
        => evidence.Gaps
            .Where(gap => ReadingAt(gap.Until) > end)
            .Select(gap => Math.Max(end, ReadingAt(gap.From)))
            .DefaultIfEmpty(int.MaxValue)
            .Min();

    private static double LevelOf(ReadOnlySpan<byte> song)
    {
        double[] steps = new double[(song.Length + ReadingsInAStep - 1) / ReadingsInAStep];

        for (int step = 0; step < steps.Length; step++)
        {
            steps[step] = LoudestOf(song[(step * ReadingsInAStep)..Math.Min((step + 1) * ReadingsInAStep, song.Length)]);
        }

        Array.Sort(steps);

        return steps[steps.Length / 2];
    }

    private static double LoudestOf(ReadOnlySpan<byte> readings)
    {
        byte loudest = SoundLoudness.Silent;

        foreach (byte reading in readings)
        {
            loudest = Math.Min(loudest, reading);
        }

        return -SoundLoudness.DecibelsBelowFullScale(loudest);
    }

    private static int FirstAbove(ReadOnlySpan<byte> readings, double dbfs)
    {
        for (int at = 0; at < readings.Length; at++)
        {
            if (-SoundLoudness.DecibelsBelowFullScale(readings[at]) > dbfs)
            {
                return at;
            }
        }

        return -1;
    }

    private static int ReadingAt(TimeSpan at) => (int)Math.Round(at / SegmentEvidence.LoudnessStep);
}

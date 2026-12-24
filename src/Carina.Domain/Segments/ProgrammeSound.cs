namespace Carina.Domain.Segments;

public sealed class ProgrammeSound
{
    public const double SoftDecibels = 15;

    public static readonly TimeSpan ShortestProgramme = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly double?[] levels;

    private readonly double?[] likeness;

    private readonly byte?[] captions;

    private readonly double level;

    private readonly double softShare;

    private readonly double? usualLikeness;

    private ProgrammeSound(SegmentEvidence evidence, double?[] levels, bool[] measured)
    {
        this.levels = levels;
        likeness = [.. evidence.Channels.ToArray().Select(channel => channel.Likeness)];
        captions = [.. evidence.Captions.ToArray().Select((shown, second) => IsLost(evidence, Second * second) ? null : (byte?)shown)];

        double[] own = [.. levels.Where((_, at) => measured[at]).OfType<double>()];

        level = Median(own);
        softShare = SoftShareOf(own);

        double[] alike = [.. likeness.Where((_, at) => IsMeasured(measured, at)).OfType<double>()];

        usualLikeness = alike.Length is 0 ? null : Median(alike);
    }

    private static int StepsAChannelStep => (int)(SegmentEvidence.ChannelStep / SegmentEvidence.LoudnessStep);

    public static ProgrammeSound Of(SegmentEvidence evidence, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(around);

        double?[] levels = Heard(evidence);
        bool[] measured = new bool[levels.Length];

        Mark(measured, around.Programme.Starts, around.Programme.Ends, true);

        foreach (AdvertStretch advert in around.Stretches)
        {
            Mark(measured, advert.Starts, advert.Ends, false);
        }

        if (levels.Where((level, at) => measured[at] && level is not null).Count() < ShortestProgramme / SegmentEvidence.LoudnessStep)
        {
            Array.Fill(measured, true);
        }

        return new ProgrammeSound(evidence, levels, measured);
    }

    public double SoftShareIn(TimeSpan from, TimeSpan to) => Told(from, to, SoftShareOf, softShare);

    public double LevelIn(TimeSpan from, TimeSpan to) => Told(from, to, Median, level);

    public double LikenessIn(TimeSpan from, TimeSpan to)
    {
        double[] inside = [.. likeness[Within(from / SegmentEvidence.ChannelStep, to / SegmentEvidence.ChannelStep, likeness.Length)].OfType<double>()];

        return inside.Length > 0 && usualLikeness is { } usual ? inside.Average() - usual : 0;
    }

    public double CaptionShareIn(TimeSpan from, TimeSpan to)
    {
        byte[] inside = [.. captions[Within(Math.Ceiling(from / Second), to / Second, captions.Length)].OfType<byte>()];

        return inside.Length is 0 ? 0 : inside.Count(second => second is CaptionPresence.Shown) / (double)inside.Length;
    }

    public double UnevennessIn(TimeSpan from, TimeSpan to)
    {
        int second = (int)(Second / SegmentEvidence.LoudnessStep);
        double?[] seconds = [.. LevelsIn(from, to).Chunk(second).Where(chunk => chunk.Length == second).Select(PowerOf)];
        double[] steps = [.. seconds.Zip(seconds.Skip(1), (one, next) => next - one).OfType<double>()];

        if (steps.Length is 0)
        {
            return 0;
        }

        double mean = steps.Average();

        return Math.Sqrt(steps.Average(step => (step - mean) * (step - mean)));
    }

    private static double?[] Heard(SegmentEvidence evidence)
    {
        double?[] levels = [.. evidence.Loudness.ToArray().Select(loudness => (double?)-SoundLoudness.DecibelsBelowFullScale(loudness))];

        foreach (LearningDataGap gap in evidence.Gaps)
        {
            levels.AsSpan(Within(gap.From / SegmentEvidence.LoudnessStep, Math.Ceiling(gap.Until / SegmentEvidence.LoudnessStep), levels.Length)).Clear();
        }

        return levels;
    }

    private static bool IsLost(SegmentEvidence evidence, TimeSpan second) => evidence.Gaps.Any(gap => gap.From < second + Second && gap.Until > second);

    private static double? PowerOf(double?[] second)
        => second.Any(step => step is null) ? null : 10 * Math.Log10(second.OfType<double>().Average(decibels => Math.Pow(10, decibels / 10)));

    private static void Mark(bool[] measured, TimeSpan from, TimeSpan to, bool isMeasured)
        => measured.AsSpan(Within(from / SegmentEvidence.LoudnessStep, to / SegmentEvidence.LoudnessStep, measured.Length)).Fill(isMeasured);

    private static bool IsMeasured(bool[] measured, int channelStep) => channelStep * StepsAChannelStep < measured.Length && measured[channelStep * StepsAChannelStep];

    private static Range Within(double first, double end, int count)
    {
        int from = (int)Math.Clamp(first, 0, count);

        return from..(int)Math.Clamp(end, from, count);
    }

    private static double Median(double[] values)
    {
        double[] sorted = [.. values.Order()];

        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private double Told(TimeSpan from, TimeSpan to, Func<double[], double> measure, double own)
        => LevelsIn(from, to).OfType<double>().ToArray() is { Length: > 0 } heard ? measure(heard) - own : 0;

    private double?[] LevelsIn(TimeSpan from, TimeSpan to) => levels[Within(from / SegmentEvidence.LoudnessStep, to / SegmentEvidence.LoudnessStep, levels.Length)];

    private double SoftShareOf(double[] stretch) => stretch.Count(decibels => decibels < level - SoftDecibels) / (double)stretch.Length;
}

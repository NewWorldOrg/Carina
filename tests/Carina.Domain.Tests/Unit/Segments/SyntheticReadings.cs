using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

internal sealed class SyntheticReadings
{
    public const byte Loud = 40;

    public const byte Pause = 130;

    public const byte Hushed = 140;

    public const byte AlikeChannels = 190;

    public const byte BetweenWords = 80;

    public const byte DiedAway = 100;

    public const int FramesASecond = 10;

    private const int ReadingsOfAWord = 5;

    public static readonly TimeSpan LoudnessStep = TimeSpan.FromTicks(TimeSpan.TicksPerSecond * SoundLoudness.Hop / SoundReader.SampleRate);

    public static readonly TimeSpan SoundStep = SegmentMatcher.Frame;

    public static readonly TimeSpan ChannelStep = TimeSpan.FromTicks(TimeSpan.TicksPerSecond * ChannelDifference.Hop / SoundReader.SampleRate);

    private readonly TimeSpan length;

    private readonly TimeSpan frameStep;

    private readonly byte[] loudness;

    private readonly uint[] fingerprints;

    private readonly ChannelDifference[] channels;

    private readonly FrameLight[] frames;

    private readonly List<LearningDataGap> gaps = [];

    private byte[] outlines = [];

    private byte[] captions = [];

    private CaptionLineStart[] captionLines = [];

    public SyntheticReadings(double lengthSeconds, double? reachSeconds = null, int framesASecond = FramesASecond)
    {
        double reach = reachSeconds ?? lengthSeconds;

        length = TimeSpan.FromSeconds(lengthSeconds);
        frameStep = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / framesASecond);
        loudness = [.. Enumerable.Repeat(Loud, (int)Math.Ceiling(reach / LoudnessStep.TotalSeconds))];
        fingerprints = SyntheticFilm.SoundOf(0)[..(int)Math.Ceiling(reach / SoundStep.TotalSeconds)].ToArray();
        channels = [.. Enumerable.Repeat(new ChannelDifference(AlikeChannels, 100), (int)Math.Ceiling(reach / ChannelStep.TotalSeconds))];
        frames = [.. Enumerable.Range(0, (int)Math.Floor(reach * framesASecond) + 1).Select(frame => new FrameLight(SyntheticFilm.BrightnessAt((frameStep * frame).TotalSeconds), 2))];
    }

    public SyntheticReadings Showing(double from, double to, int film, double startingAt = 0)
        => Lit(from, to, second => SyntheticFilm.BrightnessAt(second - from + startingAt, film)).Sounding(from, to, film, startingAt);

    public SyntheticReadings Sounding(double from, double to, int film, double startingAt = 0)
    {
        int first = (int)Reading(from, SoundStep);
        int length = Math.Min((int)Reading(to, SoundStep), fingerprints.Length) - first;

        SyntheticFilm.SoundOf(film).Slice((int)Reading(startingAt, SoundStep), length).CopyTo(fingerprints.AsSpan(first));

        return this;
    }

    public SyntheticReadings Talking(double from, double to, int voice) => Sounding(from, to, voice, from).Moving(from, to);

    public SyntheticReadings Moving(double from, double to, byte louder = Loud, byte quieter = Loud + 20)
    {
        for (long at = Reading(from, LoudnessStep); at < Reading(to, LoudnessStep) && at < loudness.Length; at++)
        {
            loudness[at] = at / ReadingsOfAWord % 2 is 0 ? louder : quieter;
        }

        return this;
    }

    public SyntheticReadings Disturbed(double from, double to, int bits)
    {
        for (long at = Reading(from, SoundStep); at < Reading(to, SoundStep) && at < fingerprints.Length; at++)
        {
            fingerprints[at] ^= (1u << bits) - 1;
        }

        return this;
    }

    public SyntheticReadings Lit(double from, double to, Func<double, byte> brightness)
    {
        for (long frame = Reading(from, frameStep); frame < Math.Min(frames.Length, Reading(to, frameStep)); frame++)
        {
            frames[frame] = frames[frame] with { Brightness = brightness((frameStep * frame).TotalSeconds) };
        }

        return this;
    }

    public SyntheticReadings Quiet(double from, double to, byte level = SoundLoudness.Silent)
    {
        for (long at = Reading(from, LoudnessStep); at < Reading(to, LoudnessStep) && at < loudness.Length; at++)
        {
            loudness[at] = level;
        }

        return this;
    }

    public SyntheticReadings Lost(double from, double to) => Unseen(from, to).Quiet(from, to);

    public SyntheticReadings Unseen(double from, double to)
    {
        gaps.Add(new LearningDataGap(TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to)));

        return this;
    }

    public SyntheticReadings QuietAround(double at, double lasting = 0.5, byte level = SoundLoudness.Silent)
    {
        long middle = Reading(at, LoudnessStep);
        long half = (long)Math.Round(lasting / 2 / LoudnessStep.TotalSeconds, MidpointRounding.AwayFromZero);

        for (long reading = Math.Max(0, middle - half); reading < middle + half && reading < loudness.Length; reading++)
        {
            loudness[reading] = level;
        }

        return this;
    }

    public SyntheticReadings Spoken(double from, double to)
    {
        for (double word = from; word + 2 < to; word += 3)
        {
            Quiet(word + 2, Math.Min(word + 3, to), BetweenWords);
        }

        return this;
    }

    public SyntheticReadings Cut(double at, double score)
    {
        long frame = Reading(at, frameStep);

        if (frame < frames.Length)
        {
            frames[frame] = frames[frame] with { Change = (byte)Math.Min(255, Math.Ceiling(score * 255)) };
        }

        return this;
    }

    public SyntheticReadings Changing(double at, byte change)
    {
        long frame = Reading(at, frameStep);

        frames[frame] = frames[frame] with { Change = change };

        return this;
    }

    public SyntheticReadings Still(double from, double to)
    {
        for (long frame = Reading(from, frameStep); frame < Math.Min(frames.Length, Reading(to, frameStep)); frame++)
        {
            frames[frame] = frames[frame] with { Change = 0 };
        }

        return this;
    }

    public SyntheticReadings Black(double from, double to, byte brightness = 0)
    {
        for (int frame = 0; frame < frames.Length; frame++)
        {
            double at = (frameStep * frame).TotalSeconds;

            if (at >= from - 1e-9 && at <= to + 1e-9)
            {
                frames[frame] = frames[frame] with { Brightness = brightness };
            }
        }

        return this;
    }

    public SyntheticReadings Channels(double from, double to, byte correlation)
    {
        for (long at = Reading(from, ChannelStep); at < Reading(to, ChannelStep) && at < channels.Length; at++)
        {
            channels[at] = channels[at] with { Correlation = correlation };
        }

        return this;
    }

    public SyntheticReadings Corners(byte[] drawn)
    {
        outlines = drawn;

        return this;
    }

    public SyntheticReadings Captioned(Func<int, bool> shown)
    {
        captions = [.. Enumerable.Range(0, (int)Math.Ceiling(length.TotalSeconds)).Select(second => shown(second) ? CaptionPresence.Shown : CaptionPresence.Hidden)];

        return this;
    }

    public SyntheticReadings Saying(params (double At, CaptionLineKind Kind)[] lines)
    {
        captionLines = [.. lines.Select(line => new CaptionLineStart(TimeSpan.FromSeconds(line.At), line.Kind))];

        return this;
    }

    public SegmentEvidence Evidence()
        => SegmentEvidence.Of(
            length,
            loudness,
            fingerprints,
            channels,
            [.. frames.Select((light, at) => new PlacedFrame(frameStep * at, light))],
            outlines,
            captions,
            gaps,
            captionLines);

    private static long Reading(double at, TimeSpan step) => (long)Math.Round(at / step.TotalSeconds, MidpointRounding.AwayFromZero);
}

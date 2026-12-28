namespace Carina.Domain.Segments;

public readonly record struct PlacedFrame(TimeSpan At, FrameLight Light);

public sealed class SegmentEvidence
{
    public static readonly TimeSpan LoudnessStep = TimeSpan.FromTicks(TimeSpan.TicksPerSecond * SoundLoudness.Hop / SoundReader.SampleRate);

    public static readonly TimeSpan ChannelStep = TimeSpan.FromTicks(TimeSpan.TicksPerSecond * ChannelDifference.Hop / SoundReader.SampleRate);

    private readonly byte[] loudness;

    private readonly uint[] fingerprints;

    private readonly ChannelDifference[] channels;

    private readonly PlacedFrame[] frames;

    private readonly byte[] outlines;

    private readonly byte[] captions;

    private readonly CaptionLineStart[] captionLines;

    private SegmentEvidence(TimeSpan length, byte[] loudness, uint[] fingerprints, ChannelDifference[] channels, PlacedFrame[] frames, byte[] outlines, byte[] captions, LearningDataGap[] gaps, CaptionLineStart[] captionLines)
    {
        Length = length;
        this.loudness = loudness;
        this.fingerprints = fingerprints;
        this.channels = channels;
        this.frames = frames;
        this.outlines = outlines;
        this.captions = captions;
        this.captionLines = captionLines;
        Gaps = Array.AsReadOnly(gaps);
    }

    public TimeSpan Length { get; }

    public ReadOnlySpan<byte> Loudness => loudness;

    public ReadOnlySpan<uint> Fingerprints => fingerprints;

    public ReadOnlySpan<ChannelDifference> Channels => channels;

    public ReadOnlySpan<PlacedFrame> Frames => frames;

    public ReadOnlySpan<byte> Outlines => outlines;

    public ReadOnlySpan<byte> Captions => captions;

    public ReadOnlySpan<CaptionLineStart> CaptionLines => captionLines;

    public IReadOnlyList<LearningDataGap> Gaps { get; }

    public IReadOnlyList<QuietStretch> Quiets(double dbfs, TimeSpan shortest, TimeSpan longest)
        =>
        [
            .. BoundaryCandidates
                .Runs([.. loudness.Select(level => -SoundLoudness.DecibelsBelowFullScale(level) <= dbfs)])
                .Select(run => new QuietStretch(LoudnessStep * run.From, LoudnessStep * run.To))
                .Where(quiet => quiet.Length >= shortest && quiet.Length <= longest && !Gaps.Any(gap => gap.From < quiet.To && gap.Until > quiet.From)),
        ];

    public IReadOnlyList<PlacedFrame> Changes(byte least) => [.. frames.Where(frame => frame.Light.Change >= least)];

    public static SegmentEvidence Of(
        TimeSpan length,
        ReadOnlySpan<byte> loudness,
        ReadOnlySpan<uint> fingerprints,
        ReadOnlySpan<ChannelDifference> channels,
        IReadOnlyList<PlacedFrame> frames,
        ReadOnlySpan<byte> outlines,
        IReadOnlyList<byte> captions,
        IReadOnlyList<LearningDataGap> gaps,
        IReadOnlyList<CaptionLineStart>? captionLines = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(length, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(captions);
        ArgumentNullException.ThrowIfNull(gaps);

        for (int at = 1; at < frames.Count; at++)
        {
            if (frames[at].At <= frames[at - 1].At)
            {
                throw new ArgumentException("Frames follow one another in time.", nameof(frames));
            }
        }

        if (outlines.Length % CornerOutline.Bytes is not 0)
        {
            throw new ArgumentException($"Corner outlines come {CornerOutline.Bytes} bytes a second.", nameof(outlines));
        }

        if (captions.Any(second => second is not (CaptionPresence.Hidden or CaptionPresence.Shown)))
        {
            throw new ArgumentException("A second either shows captions or does not.", nameof(captions));
        }

        CaptionLineStart[] lines = [.. captionLines ?? []];

        if (lines.Zip(lines.Skip(1)).Any(pair => pair.Second.At <= pair.First.At))
        {
            throw new ArgumentException("Caption lines follow one another in time.", nameof(captionLines));
        }

        return new SegmentEvidence(length, loudness.ToArray(), fingerprints.ToArray(), channels.ToArray(), [.. frames], outlines.ToArray(), [.. captions], [.. gaps], lines);
    }

    public static SegmentEvidence Of(IEnumerable<LearningDataPart> parts, TimeSpan length, IReadOnlyList<LearningDataGap> gaps)
    {
        ArgumentNullException.ThrowIfNull(parts);

        LearningDataPart[] held = [.. parts.OrderBy(part => part.Index)];
        byte[] loudness = Filled(held, LearningDataKind.Loudness, SoundLoudness.PerChunk, SoundLoudness.Silent, part => part.Loudness.ToArray());
        ChannelDifference[] channels = Filled(
            held,
            LearningDataKind.ChannelDifferences,
            ChannelDifference.PerChunk,
            new ChannelDifference(ChannelDifference.Unmeasured, SoundLoudness.Silent),
            part => part.Channels.ToArray());
        byte[] outlines = IsWithoutAGap(held, LearningDataKind.CornerOutlines)
            ? Filled(held, LearningDataKind.CornerOutlines, CornerOutline.PerChunk * CornerOutline.Bytes, (byte)0, part => part.CornerOutlines.ToArray())
            : [];
        PlacedFrame[] frames = FramesOf(held);
        byte[] captions = Filled(held, LearningDataKind.CaptionPresence, CaptionPresence.PerChunk, CaptionPresence.Hidden, part => part.Captions.ToArray());

        CaptionLineStart[] captionLines = IsWithoutAGap(held, LearningDataKind.CaptionLines) && LearningData.ChunkStarts(held.Count(part => part.Kind is LearningDataKind.CaptionLines)) >= length
            ? [.. held.SelectMany(part => part.CaptionLines.ToArray()).Where(line => line.At < length)]
            : [];

        return Of(length, loudness, FingerprintsOf(held), channels, frames, outlines, captions, gaps, captionLines);
    }

    public static PlacedFrame[] FramesOf(IEnumerable<LearningDataPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        return [.. parts.Where(part => part.Kind is LearningDataKind.FrameLights).OrderBy(part => part.Index).SelectMany(Placed)];
    }

    public static uint[] FingerprintsOf(IEnumerable<LearningDataPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        return Filled([.. parts], LearningDataKind.SoundFingerprints, SoundFingerprint.PerChunk, 0u, part => part.Fingerprints.ToArray());
    }

    private static bool IsWithoutAGap(LearningDataPart[] parts, LearningDataKind kind)
        => parts.Where(part => part.Kind == kind).Select((part, at) => part.Index == at).All(follows => follows);

    private static T[] Filled<T>(LearningDataPart[] parts, LearningDataKind kind, int perChunk, T missing, Func<LearningDataPart, T[]> readings)
    {
        LearningDataPart[] ofKind = [.. parts.Where(part => part.Kind == kind)];
        long reach = ofKind.Select(part => ((long)part.Index * perChunk) + readings(part).Length).DefaultIfEmpty(0).Max();
        T[] filled = new T[checked((int)reach)];

        Array.Fill(filled, missing);

        foreach (LearningDataPart part in ofKind)
        {
            T[] read = readings(part);

            Array.Copy(read, 0, filled, (long)part.Index * perChunk, read.Length);
        }

        return filled;
    }

    private static IEnumerable<PlacedFrame> Placed(LearningDataPart part)
    {
        FrameClock clock = part.Clock ?? throw new ArgumentException("The light of frames comes with the clock they fall on.", nameof(part));
        FrameLight[] lights = part.Frames.ToArray();

        return lights.Select((light, at) => new PlacedFrame(clock.At(at), light));
    }
}

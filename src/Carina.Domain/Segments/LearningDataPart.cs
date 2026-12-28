namespace Carina.Domain.Segments;

public sealed class LearningDataPart
{
    private readonly uint[] fingerprints;

    private readonly byte[] loudness;

    private readonly ChannelDifference[] channels;

    private readonly FrameLight[] frames;

    private readonly byte[] outlines;

    private readonly byte[] captions;

    private readonly CaptionLineStart[] captionLines;

    private LearningDataPart(
        LearningDataKind kind,
        int index,
        FrameClock? clock,
        uint[] fingerprints,
        byte[] loudness,
        ChannelDifference[] channels,
        FrameLight[] frames,
        byte[] outlines,
        byte[] captions,
        CaptionLineStart[] captionLines)
    {
        Kind = kind;
        Index = index;
        Clock = clock;
        this.fingerprints = fingerprints;
        this.loudness = loudness;
        this.channels = channels;
        this.frames = frames;
        this.outlines = outlines;
        this.captions = captions;
        this.captionLines = captionLines;
    }

    public LearningDataKind Kind { get; }

    public int Index { get; }

    public TimeSpan Starts => LearningData.ChunkStarts(Index);

    public FrameClock? Clock { get; }

    public ReadOnlySpan<uint> Fingerprints => fingerprints;

    public ReadOnlySpan<byte> Loudness => loudness;

    public ReadOnlySpan<ChannelDifference> Channels => channels;

    public ReadOnlySpan<FrameLight> Frames => frames;

    public ReadOnlySpan<byte> CornerOutlines => outlines;

    public ReadOnlySpan<byte> Captions => captions;

    public ReadOnlySpan<CaptionLineStart> CaptionLines => captionLines;

    public int Count => Kind switch
    {
        LearningDataKind.SoundFingerprints => fingerprints.Length,
        LearningDataKind.Loudness => loudness.Length,
        LearningDataKind.ChannelDifferences => channels.Length,
        LearningDataKind.FrameLights => frames.Length,
        LearningDataKind.CornerOutlines => outlines.Length / CornerOutline.Bytes,
        LearningDataKind.CaptionPresence => captions.Length,
        LearningDataKind.CaptionLines => captionLines.Length,
        _ => throw Unknown(Kind),
    };

    public static LearningDataPart Of(LearningDataChunk chunk, LearningDataKind kind)
    {
        ArgumentNullException.ThrowIfNull(chunk);

        return kind switch
        {
            LearningDataKind.SoundFingerprints => new(kind, chunk.Index, null, chunk.Fingerprints.ToArray(), [], [], [], [], [], []),
            LearningDataKind.Loudness => new(kind, chunk.Index, null, [], chunk.Loudness.ToArray(), [], [], [], [], []),
            LearningDataKind.ChannelDifferences => new(kind, chunk.Index, null, [], [], chunk.Channels.ToArray(), [], [], [], []),
            LearningDataKind.FrameLights => new(kind, chunk.Index, chunk.Clock, [], [], [], chunk.Frames.ToArray(), [], [], []),
            LearningDataKind.CornerOutlines => new(kind, chunk.Index, null, [], [], [], [], chunk.CornerOutlines.ToArray(), [], []),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A chunk gathered from a recording holds no data of this kind."),
        };
    }

    public static LearningDataPart OfCaptions(int index, ReadOnlySpan<byte> seconds)
    {
        string? fault = CaptionsFault(index, seconds);

        return fault is null
            ? new(LearningDataKind.CaptionPresence, index, null, [], [], [], [], [], seconds.ToArray(), [])
            : throw new ArgumentException(fault);
    }

    public static LearningDataPart OfCaptionLines(int index, ReadOnlySpan<CaptionLineStart> lines)
    {
        string? fault = CaptionLinesFault(index, lines);

        return fault is null
            ? new(LearningDataKind.CaptionLines, index, null, [], [], [], [], [], [], lines.ToArray())
            : throw new ArgumentException(fault);
    }

    internal static string? CaptionsFault(int index, ReadOnlySpan<byte> seconds)
    {
        if (index is < 0 or > LearningData.LastChunk)
        {
            return "A chunk is counted from zero, and no further than a count of seconds reaches.";
        }

        if (seconds.Length > CaptionPresence.PerChunk)
        {
            return $"A chunk holds at most {CaptionPresence.PerChunk} seconds, and this one holds {seconds.Length}.";
        }

        return seconds.ContainsAnyExcept(CaptionPresence.Hidden, CaptionPresence.Shown)
            ? "A second either shows captions or does not."
            : null;
    }

    internal static string? CaptionLinesFault(int index, ReadOnlySpan<CaptionLineStart> lines)
    {
        if (index is < 0 or > LearningData.LastChunk)
        {
            return "A chunk is counted from zero, and no further than a count of seconds reaches.";
        }

        TimeSpan earliest = LearningData.ChunkStarts(index);
        TimeSpan ends = LearningData.ChunkStarts(index) + TimeSpan.FromSeconds(LearningData.ChunkSeconds);

        foreach (CaptionLineStart line in lines)
        {
            if (!Enum.IsDefined(line.Kind))
            {
                return $"A caption line is of one of the kinds there are, and {(byte)line.Kind} is none of them.";
            }

            if (line.At < earliest || line.At >= ends || line.At.Ticks % TimeSpan.TicksPerMillisecond is not 0)
            {
                return "The caption lines of a chunk start in it, one after another, each at a whole millisecond.";
            }

            earliest = line.At + TimeSpan.FromMilliseconds(1);
        }

        return null;
    }

    internal static LearningDataPart Read(LearningDataKind kind, int index, FrameClock? clock, byte[] readings) => kind switch
    {
        LearningDataKind.SoundFingerprints => new(kind, index, null, LearningDataFormat.Fingerprints(readings), [], [], [], [], [], []),
        LearningDataKind.Loudness => new(kind, index, null, [], readings, [], [], [], [], []),
        LearningDataKind.ChannelDifferences => new(kind, index, null, [], [], LearningDataFormat.Channels(readings), [], [], [], []),
        LearningDataKind.FrameLights => new(kind, index, clock, [], [], [], LearningDataFormat.Frames(readings), [], [], []),
        LearningDataKind.CornerOutlines => new(kind, index, null, [], [], [], [], readings, [], []),
        LearningDataKind.CaptionPresence => new(kind, index, null, [], [], [], [], [], readings, []),
        LearningDataKind.CaptionLines => new(kind, index, null, [], [], [], [], [], [], LearningDataFormat.CaptionLines(index, readings)),
        _ => throw Unknown(kind),
    };

    internal static ArgumentOutOfRangeException Unknown(LearningDataKind kind)
        => new(nameof(kind), kind, "This is none of the kinds of learning data.");
}

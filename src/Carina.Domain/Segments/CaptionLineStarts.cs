using Carina.Domain.Captions;

namespace Carina.Domain.Segments;

public readonly record struct CaptionLineStart(TimeSpan At, CaptionLineKind Kind);

public static class CaptionLineStarts
{
    public const int PerChunk = LearningData.ChunkSeconds * 1000;

    private const long ChunkTicks = LearningData.ChunkSeconds * TimeSpan.TicksPerSecond;

    public static IReadOnlyList<LearningDataPart> Parts(CaptionRecord record, TimeSpan length)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, TimeSpan.Zero);

        ILookup<int, CaptionLineStart> starting = Placed(record, length).ToLookup(line => (int)(line.At.Ticks / ChunkTicks));
        int chunks = (int)((length.Ticks + ChunkTicks - 1) / ChunkTicks);

        return [.. Enumerable.Range(0, chunks).Select(index => LearningDataPart.OfCaptionLines(index, [.. starting[index]]))];
    }

    private static IEnumerable<CaptionLineStart> Placed(CaptionRecord record, TimeSpan length)
        => (record.Lines ?? [])
            .Select(line => new CaptionLineStart(OnTheRecording(line.At - record.StartsAt), CaptionLineKinds.Of(line.Text)))
            .Where(line => line.At < length)
            .OrderBy(line => line.At)
            .GroupBy(line => line.At)
            .Select(together => together.Last());

    private static TimeSpan OnTheRecording(TimeSpan at)
        => at > TimeSpan.Zero ? TimeSpan.FromTicks(at.Ticks - (at.Ticks % TimeSpan.TicksPerMillisecond)) : TimeSpan.Zero;
}

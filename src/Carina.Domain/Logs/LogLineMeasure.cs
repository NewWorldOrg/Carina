namespace Carina.Domain.Logs;

public sealed record LogLineMeasure(long Lines, long Bytes, long LastId, DateTime? Earliest, DateTime? Latest)
{
    public static LogLineMeasure None { get; } = new(0, 0, 0, null, null);
}

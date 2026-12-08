namespace Carina.Domain.Logs;

public sealed record LogLineMeasure(long Lines, long Bytes, long LastId)
{
    public static LogLineMeasure None { get; } = new(0, 0, 0);
}

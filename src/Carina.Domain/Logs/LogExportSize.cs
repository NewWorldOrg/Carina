namespace Carina.Domain.Logs;

public sealed record LogExportSize(long Lines, long Bytes, bool Compressed, bool TooLarge)
{
    public const int HeadWidth = 42;

    public static LogExportSize Of(LogLineMeasure measure, LogExportLimits limits)
    {
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentNullException.ThrowIfNull(limits);

        long bytes = measure.Bytes + (measure.Lines * HeadWidth);

        return new LogExportSize(measure.Lines, bytes, bytes > limits.CompressedAbove, bytes > limits.RefusedAbove);
    }
}

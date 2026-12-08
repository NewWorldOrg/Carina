namespace Carina.Domain.Logs;

public sealed record LogExportSize(long Lines, long Bytes, bool Compressed, bool TooLarge)
{
    public const int HeadWidth = 42;

    public const int Indent = 4;

    public static long IndentsOf(string message, string? exception)
    {
        ArgumentNullException.ThrowIfNull(message);

        return (Indent * BreaksIn(message)) + (exception is null ? 0 : (Indent * (BreaksIn(exception) + 1)) + 1);
    }

    private static long BreaksIn(string text) => text.Count(character => character is '\n' or '\r');

    public static LogExportSize Of(LogLineMeasure measure, LogExportLimits limits)
    {
        ArgumentNullException.ThrowIfNull(measure);
        ArgumentNullException.ThrowIfNull(limits);

        long bytes = measure.Bytes + (measure.Lines * HeadWidth);

        return new LogExportSize(measure.Lines, bytes, bytes > limits.CompressedAbove, bytes > limits.RefusedAbove);
    }
}

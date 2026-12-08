namespace Carina.Domain.Logs;

public sealed record LogExportLimits(long CompressedAbove, long RefusedAbove)
{
    public static LogExportLimits Default { get; } = new(20_000_000, 200_000_000);
}

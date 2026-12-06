namespace Carina.Domain.Logs;

public sealed record LogLineExport(IReadOnlyList<LogLine> Lines, long Omitted)
{
    public const int MostExported = 10_000;
}

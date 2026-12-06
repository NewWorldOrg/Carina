namespace Carina.Domain.Logs;

public sealed record LogLineAsk
{
    public const int ListedByDefault = 50;

    public const int MostListed = 200;

    private LogLineAsk(LogLineFilter filter, long? before, long? after, int limit)
    {
        Filter = filter;
        Before = before;
        After = after;
        Limit = limit;
    }

    public LogLineFilter Filter { get; }

    public long? Before { get; }

    public long? After { get; }

    public int Limit { get; }

    public static LogLineAsk? For(LogLineFilter filter, long? before, long? after, int? limit)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (before is < 1 || after is < 0 || limit is < 1)
        {
            return null;
        }

        return new LogLineAsk(filter, before, after, Math.Min(limit ?? ListedByDefault, MostListed));
    }
}

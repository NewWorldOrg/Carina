namespace Carina.Domain.Logs;

public sealed record LogWindow(DateTime From, DateTime To)
{
    public bool Holds(DateTime at) => at >= From && at <= To;
}

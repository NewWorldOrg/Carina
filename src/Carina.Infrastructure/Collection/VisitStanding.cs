namespace Carina.Infrastructure.Collection;

public static class VisitStanding
{
    public static string Of<TOutcome>(TOutcome outcome, VisitEnding ending, Exception? cause)
        where TOutcome : struct, Enum
        => string.Join('/', outcome.ToString(), ending.ToString(), cause?.GetType().FullName);
}

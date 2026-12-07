namespace Carina.Infrastructure.Encodings;

public sealed class TroublesToldLately(TimeProvider clock)
{
    public static readonly TimeSpan ToldAgainAfter = TimeSpan.FromDays(1);

    private readonly Lock gate = new();

    private readonly Dictionary<(string Trouble, Guid Subject, string Standing), DateTime> toldAt = [];

    public int Held
    {
        get
        {
            lock (gate)
            {
                return toldAt.Count;
            }
        }
    }

    public bool IsNews(string trouble, Guid subject) => IsNews(trouble, subject, string.Empty);

    public bool IsNews(string trouble, Guid subject, string standing)
    {
        ArgumentNullException.ThrowIfNull(trouble);
        ArgumentNullException.ThrowIfNull(standing);

        DateTime now = clock.GetUtcNow().UtcDateTime;

        lock (gate)
        {
            Forget(now);

            return toldAt.TryAdd((trouble, subject, standing), now);
        }
    }

    public bool Cleared(string trouble, Guid subject)
    {
        ArgumentNullException.ThrowIfNull(trouble);

        lock (gate)
        {
            return Forget(toldAt.Keys.Where(told => told.Subject == subject && string.Equals(told.Trouble, trouble, StringComparison.Ordinal))) > 0;
        }
    }

    private void Forget(DateTime now)
        => Forget(toldAt.Where(told => now - told.Value >= ToldAgainAfter).Select(told => told.Key));

    private int Forget(IEnumerable<(string Trouble, Guid Subject, string Standing)> told)
    {
        List<(string Trouble, Guid Subject, string Standing)> forgotten = [.. told];

        foreach ((string Trouble, Guid Subject, string Standing) one in forgotten)
        {
            toldAt.Remove(one);
        }

        return forgotten.Count;
    }
}

namespace Carina.Infrastructure.Encodings;

public sealed class TroublesToldLately(TimeProvider clock)
{
    public static readonly TimeSpan ToldAgainAfter = TimeSpan.FromDays(1);

    private readonly Lock gate = new();

    private readonly Dictionary<(string Trouble, Guid Subject), DateTime> toldAt = [];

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

    public bool IsNews(string trouble, Guid subject)
    {
        ArgumentNullException.ThrowIfNull(trouble);

        DateTime now = clock.GetUtcNow().UtcDateTime;

        lock (gate)
        {
            Forget(now);

            return toldAt.TryAdd((trouble, subject), now);
        }
    }

    public bool Cleared(string trouble, Guid subject)
    {
        ArgumentNullException.ThrowIfNull(trouble);

        lock (gate)
        {
            return toldAt.Remove((trouble, subject));
        }
    }

    private void Forget(DateTime now)
    {
        foreach ((string Trouble, Guid Subject) told in toldAt.Where(told => now - told.Value >= ToldAgainAfter).Select(told => told.Key).ToList())
        {
            toldAt.Remove(told);
        }
    }
}

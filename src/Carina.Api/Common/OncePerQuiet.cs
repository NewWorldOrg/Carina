namespace Carina.Api.Common;

public sealed class OncePerQuiet(TimeProvider clock, TimeSpan quiet, int mostRemembered)
{
    private readonly Dictionary<string, DateTime> lastSaid = new(StringComparer.Ordinal);

    private readonly Lock turn = new();

    public bool MaySay(string what)
    {
        ArgumentNullException.ThrowIfNull(what);

        DateTime now = clock.GetUtcNow().UtcDateTime;

        lock (turn)
        {
            if (lastSaid.TryGetValue(what, out DateTime said) && now - said < quiet)
            {
                return false;
            }

            if (lastSaid.Count >= mostRemembered)
            {
                ForgetWhatIsOutOfTheQuiet(now);
            }

            if (lastSaid.Count >= mostRemembered && !lastSaid.ContainsKey(what))
            {
                return false;
            }

            lastSaid[what] = now;

            return true;
        }
    }

    private void ForgetWhatIsOutOfTheQuiet(DateTime now)
    {
        foreach (string stale in lastSaid.Where(entry => now - entry.Value >= quiet).Select(entry => entry.Key).ToList())
        {
            lastSaid.Remove(stale);
        }
    }
}

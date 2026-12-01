using System.Collections.Concurrent;

using Carina.Domain.Auth;
using Carina.Domain.DataBroadcast;

namespace Carina.Infrastructure.DataBroadcast;

public sealed class HybridcastLaunchShelf(TimeProvider clock, PlaybackGrantPolicy policy) : IHybridcastLaunches
{
    public const int MostHeld = 64;

    private readonly ConcurrentDictionary<string, Kept> held = new(StringComparer.Ordinal);

    private static readonly CancellationToken AlreadyEnded = new(canceled: true);

    private readonly Lock keeping = new();

    public void Keep(string carrier, HybridcastLaunch launch)
    {
        ArgumentNullException.ThrowIfNull(launch);

        string digest = PlaybackGrant.DigestOf(Unguessable.Validated(carrier, nameof(carrier)));

        lock (keeping)
        {
            foreach (KeyValuePair<string, Kept> lapsed in held.Where(entry => HasLapsed(entry.Value)).ToList())
            {
                held.TryRemove(lapsed);
            }

            if (held.Count >= MostHeld)
            {
                held.TryRemove(held.MinBy(entry => entry.Value.At));
            }

            held[digest] = new Kept(launch, clock.GetUtcNow(), new CancellationTokenSource());
        }
    }

    public HybridcastLaunch? Find(string? carrier) => Found(carrier)?.Launch;

    public CancellationToken EndingOf(string? carrier) => Found(carrier)?.Ending.Token ?? AlreadyEnded;

    public void ForgetAll()
    {
        List<Kept> forgotten;

        lock (keeping)
        {
            forgotten = [.. held.Values];
            held.Clear();
        }

        foreach (Kept kept in forgotten)
        {
            kept.Ending.Cancel();
        }
    }

    private Kept? Found(string? carrier)
    {
        if (!Unguessable.IsOne(carrier) || !held.TryGetValue(PlaybackGrant.DigestOf(carrier!), out Kept? kept))
        {
            return null;
        }

        return HasLapsed(kept) ? null : kept;
    }

    private bool HasLapsed(Kept kept) => clock.GetUtcNow() >= kept.At + PlaybackTicketPolicy.LongestLifetime + policy.Lifetime;

    private sealed record Kept(HybridcastLaunch Launch, DateTimeOffset At, CancellationTokenSource Ending);
}

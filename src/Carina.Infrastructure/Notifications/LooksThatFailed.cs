using System.Collections.Concurrent;

namespace Carina.Infrastructure.Notifications;

public sealed record FailedLook(string Kind, Guid Source, int Failures);

public sealed class LooksThatFailed
{
    private readonly ConcurrentDictionary<(string Scope, string Kind, Guid Source), int> failures = new();

    public int Failed(string scope, string kind, Guid source)
        => failures.AddOrUpdate((scope, kind, source), 1, (_, before) => before + 1);

    public int? Recovered(string scope, string kind, Guid source)
        => failures.TryRemove((scope, kind, source), out int failed) ? failed : null;

    public IReadOnlyList<FailedLook> KeepOnly(string scope, IReadOnlySet<(string Kind, Guid Source)> stillLookedAt)
    {
        ArgumentNullException.ThrowIfNull(stillLookedAt);

        List<FailedLook> gone = [];

        foreach ((string Scope, string Kind, Guid Source) held in failures.Keys)
        {
            if (held.Scope == scope && !stillLookedAt.Contains((held.Kind, held.Source)) && failures.TryRemove(held, out int failed))
            {
                gone.Add(new FailedLook(held.Kind, held.Source, failed));
            }
        }

        return gone;
    }
}

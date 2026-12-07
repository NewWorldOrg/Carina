using System.Collections.Concurrent;

namespace Carina.Infrastructure.Notifications;

public sealed record FailedLook(string Kind, Guid Source, int Failures, Exception Last);

public readonly record struct FailedLookCount(int Failures, bool IsNews);

public sealed class LooksThatFailed
{
    private readonly ConcurrentDictionary<(string Scope, string Kind, Guid Source), Held> failures = new();

    public FailedLookCount Failed(string scope, string kind, Guid source, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        Held now = failures.AddOrUpdate(
            (scope, kind, source),
            _ => new Held(1, failure, true),
            (_, before) => new Held(before.Failures + 1, failure, before.Last.GetType() != failure.GetType()));

        return new FailedLookCount(now.Failures, now.IsNews);
    }

    public int? Recovered(string scope, string kind, Guid source)
        => failures.TryRemove((scope, kind, source), out Held? failed) ? failed.Failures : null;

    public IReadOnlyList<FailedLook> KeepOnly(string scope, IReadOnlySet<(string Kind, Guid Source)> stillLookedAt)
    {
        ArgumentNullException.ThrowIfNull(stillLookedAt);

        List<FailedLook> gone = [];

        foreach ((string Scope, string Kind, Guid Source) held in failures.Keys)
        {
            if (held.Scope == scope && !stillLookedAt.Contains((held.Kind, held.Source)) && failures.TryRemove(held, out Held? failed))
            {
                gone.Add(new FailedLook(held.Kind, held.Source, failed.Failures, failed.Last));
            }
        }

        return gone;
    }

    private sealed record Held(int Failures, Exception Last, bool IsNews);
}

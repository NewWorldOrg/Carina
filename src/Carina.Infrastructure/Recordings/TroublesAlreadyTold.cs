using System.Collections.Concurrent;

namespace Carina.Infrastructure.Recordings;

public sealed class TroublesAlreadyTold
{
    private readonly ConcurrentDictionary<(string Trouble, Guid Subject), string> told = new();

    public bool IsNews(string trouble, Guid subject, string standing)
    {
        ArgumentNullException.ThrowIfNull(trouble);
        ArgumentNullException.ThrowIfNull(standing);

        (string Trouble, Guid Subject) key = (trouble, subject);
        bool news = !told.TryGetValue(key, out string? last) || !string.Equals(last, standing, StringComparison.Ordinal);

        told[key] = standing;

        return news;
    }

    public bool Cleared(string trouble, Guid subject)
    {
        ArgumentNullException.ThrowIfNull(trouble);

        return told.TryRemove((trouble, subject), out _);
    }

    public void KeepOnly(string trouble, IReadOnlySet<Guid> subjects)
    {
        ArgumentNullException.ThrowIfNull(trouble);
        ArgumentNullException.ThrowIfNull(subjects);

        foreach ((string Trouble, Guid Subject) held in told.Keys)
        {
            if (string.Equals(held.Trouble, trouble, StringComparison.Ordinal) && !subjects.Contains(held.Subject))
            {
                told.TryRemove(held, out _);
            }
        }
    }
}

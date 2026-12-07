using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class EndsAlreadyAsked
{
    private readonly ConcurrentDictionary<RecordingId, DateTime> asked = new();

    private readonly ConcurrentDictionary<RecordingId, DateTime> unanswered = new();

    public bool AlreadyPut(RecordingId recording, DateTime endsAt)
        => asked.TryGetValue(recording, out DateTime last) && endsAt <= last;

    public void Answered(RecordingId recording, DateTime endsAt)
    {
        asked.AddOrUpdate(recording, endsAt, (_, last) => endsAt > last ? endsAt : last);
        unanswered.TryRemove(recording, out _);
    }

    public bool FirstLeftUnanswered(RecordingId recording, DateTime endsAt)
    {
        bool first = !unanswered.TryGetValue(recording, out DateTime last) || last != endsAt;

        unanswered[recording] = endsAt;

        return first;
    }

    public void KeepOnly(IReadOnlySet<RecordingId> running)
    {
        ArgumentNullException.ThrowIfNull(running);

        foreach (RecordingId held in asked.Keys)
        {
            if (!running.Contains(held))
            {
                asked.TryRemove(held, out _);
            }
        }

        foreach (RecordingId held in unanswered.Keys)
        {
            if (!running.Contains(held))
            {
                unanswered.TryRemove(held, out _);
            }
        }
    }
}

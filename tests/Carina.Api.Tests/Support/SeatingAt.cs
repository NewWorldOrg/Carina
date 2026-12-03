using Carina.Domain.Streaming;

using Puppis.Contracts;

namespace Carina.Api.Tests.Support;

internal sealed class SeatingAt(ILiveWireSource source) : ILiveSessionManager
{
    private readonly Lock gate = new();

    private readonly List<LiveSessionKey> asked = [];

    private readonly List<LiveChannelKey> reached = [];

    private readonly List<LiveSessionKey> stopping = [];

    private int reachesHeld;

    private int reachesLetGo;

    private bool reachHeldWhileJoining;

    public IReadOnlyList<LiveSessionKey> Asked
    {
        get
        {
            lock (gate)
            {
                return [.. asked];
            }
        }
    }

    public IReadOnlyList<LiveChannelKey> Reached
    {
        get
        {
            lock (gate)
            {
                return [.. reached];
            }
        }
    }

    public SessionId? LetGoOnTheDriver { get; set; }

    public int ReachesLetGo => Volatile.Read(ref reachesLetGo);

    public bool HoldsAReach
    {
        get
        {
            lock (gate)
            {
                return reachesHeld > 0;
            }
        }
    }

    public bool ReachHeldWhileJoining => Volatile.Read(ref reachHeldWhileJoining);

    public IReadOnlyList<LiveSessionKey> Stopping
    {
        get
        {
            lock (gate)
            {
                return [.. stopping];
            }
        }
    }

    public TaskCompletionSource? StoppingHeld { get; set; }

    public async Task<SessionId?> StopIfNobodyIsWatchingAsync(LiveSessionKey key, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            stopping.Add(key);
        }

        if (StoppingHeld is { } held)
        {
            await held.Task.WaitAsync(cancellationToken);
        }

        return LetGoOnTheDriver;
    }

    public Task<LiveHandover> HandOverAsync(LiveChannelKey channel, CancellationToken cancellationToken)
        => Task.FromResult(LiveHandover.Refused(LiveRefusal.DriverUnavailable));

    public IDisposable Reach(LiveChannelKey channel, SessionId? replacing)
    {
        lock (gate)
        {
            reached.Add(channel);
            reachesHeld++;
        }

        return new Reaching(this);
    }

    private void LetGoOfAReach()
    {
        lock (gate)
        {
            reachesHeld--;
            reachesLetGo++;
        }
    }

    private sealed class Reaching(SeatingAt seating) : IDisposable
    {
        private int letGo;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref letGo, 1) is 0)
            {
                seating.LetGoOfAReach();
            }
        }
    }

    public async Task<LiveJoin> JoinAsync(LiveSessionKey key, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            asked.Add(key);
            reachHeldWhileJoining = reachesHeld > 0;
        }

        return await source.JoinAsync(cancellationToken) is { } viewing
            ? LiveJoin.Joined(viewing)
            : LiveJoin.Refused(LiveRefusal.TranscoderWouldNotStart, "what was being sent ended before a viewer could be seated.");
    }
}

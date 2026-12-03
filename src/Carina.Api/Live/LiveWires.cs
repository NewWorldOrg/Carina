using Carina.Domain.Auth;
using Carina.Domain.Streaming;

using SessionId = Puppis.Contracts.SessionId;

namespace Carina.Api.Live;

public sealed class LiveWires(LiveSessionSettings settings, TimeProvider clock)
{
    private readonly Lock gate = new();

    private readonly Dictionary<LiveWireId, Held> held = [];

    public Held Hold(LiveWireId? wire, Subject? viewer, CancellationToken cancellationToken)
    {
        Held holding = new(viewer, clock, cancellationToken);

        if (wire is null)
        {
            return holding;
        }

        lock (gate)
        {
            LetGoOfTheLongGone();

            if (!held.TryGetValue(wire, out Held? already) || already.IsGone)
            {
                held[wire] = holding;
            }
        }

        return holding;
    }

    public async Task<SessionId?> ReplaceAsync(
        LiveWireId replaced,
        Subject? viewer,
        LiveChannelKey asked,
        ILiveSessionManager sessions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(replaced);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(sessions);

        if (Taken(replaced, viewer) is not { } leaving)
        {
            return null;
        }

        using CancellationTokenSource deadline = new(settings.LongestWaitForTheSessionLeftToStop, clock);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        leaving.Close();

        try
        {
            await leaving.Gone.WaitAsync(leash.Token);

            return leaving.Key is { } left && !new LiveChannelKey(left.Network, left.Service).Equals(asked)
                ? await sessions.StopIfNobodyIsWatchingAsync(left, leash.Token)
                : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private Held? Taken(LiveWireId replaced, Subject? viewer)
    {
        lock (gate)
        {
            LetGoOfTheLongGone();

            if (!held.TryGetValue(replaced, out Held? leaving) || !Equals(leaving.Viewer, viewer))
            {
                return null;
            }

            held.Remove(replaced);

            return leaving;
        }
    }

    private void LetGoOfTheLongGone()
    {
        foreach (LiveWireId gone in held.Where(entry => entry.Value.GoneLongerThan(settings.Linger)).Select(entry => entry.Key).ToArray())
        {
            held.Remove(gone);
        }
    }

    public sealed class Held : IDisposable
    {
        private readonly Lock gate = new();

        private readonly TimeProvider clock;

        private readonly CancellationTokenSource closing;

        private readonly TaskCompletionSource gone = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private LiveSessionKey? key;

        private DateTimeOffset? goneAt;

        private bool replaced;

        internal Held(Subject? viewer, TimeProvider clock, CancellationToken cancellationToken)
        {
            Viewer = viewer;
            this.clock = clock;
            closing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Token = closing.Token;
        }

        public CancellationToken Token { get; }

        public bool Replaced
        {
            get
            {
                lock (gate)
                {
                    return replaced;
                }
            }
        }

        internal Subject? Viewer { get; }

        internal Task Gone => gone.Task;

        internal LiveSessionKey? Key
        {
            get
            {
                lock (gate)
                {
                    return key;
                }
            }
        }

        internal bool IsGone
        {
            get
            {
                lock (gate)
                {
                    return goneAt is not null;
                }
            }
        }

        public void Seated(LiveSessionKey seated)
        {
            ArgumentNullException.ThrowIfNull(seated);

            lock (gate)
            {
                key = seated;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (goneAt is not null)
                {
                    return;
                }

                goneAt = clock.GetUtcNow();
                closing.Dispose();
            }

            gone.TrySetResult();
        }

        internal bool GoneLongerThan(TimeSpan linger)
        {
            lock (gate)
            {
                return goneAt is { } at && clock.GetUtcNow() - at > linger;
            }
        }

        internal void Close()
        {
            lock (gate)
            {
                if (goneAt is not null)
                {
                    return;
                }

                replaced = true;
            }

            try
            {
                closing.Cancel();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }
}

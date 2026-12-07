using Carina.Domain.Auth;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

internal abstract class HlsRendition : IHlsRendition
{
    private readonly TimeProvider clock;

    private readonly Action<HlsRendition> lapsed;

    private readonly long began;

    private readonly CancellationTokenSource stopping = new();

    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly ITimer expiry;

    private DateTimeOffset askedAt;

    private bool closed;

    private bool broke;

    protected HlsRendition(
        HlsHolding holding,
        LiveProfile profile,
        HlsSegmenter segmenter,
        HlsSettings settings,
        TimeProvider clock,
        ILogger logger,
        Action<HlsRendition> lapsed)
    {
        Logger = logger;
        began = clock.GetTimestamp();
        Digest = holding.Digest;
        Watcher = holding.Watcher;
        Profile = profile;
        Segmenter = segmenter;
        Settings = settings;
        this.clock = clock;
        this.lapsed = lapsed;
        askedAt = clock.GetUtcNow();
        expiry = clock.CreateTimer(_ => Ring(), null, settings.Idle, Timeout.InfiniteTimeSpan);
    }

    public LiveProfile Profile { get; }

    public HlsWindow Window
    {
        get
        {
            lock (Gate)
            {
                return Segmenter.Window;
            }
        }
    }

    public ReadOnlyMemory<byte>? Initialisation
    {
        get
        {
            lock (Gate)
            {
                return Segmenter.Initialisation;
            }
        }
    }

    public bool Broke
    {
        get
        {
            lock (Gate)
            {
                return broke;
            }
        }
    }

    internal string Digest { get; }

    internal Subject Watcher { get; }

    internal DateTimeOffset AskedAt
    {
        get
        {
            lock (Gate)
            {
                return askedAt;
            }
        }
    }

    internal Task Life { get; private set; } = Task.CompletedTask;

    protected Lock Gate { get; } = new();

    protected ILogger Logger { get; }

    protected double SecondsHeld => Math.Round(clock.GetElapsedTime(began).TotalSeconds, 1);

    protected abstract string WhenItFails { get; }

    protected abstract object Watched { get; }

    protected HlsSegmenter Segmenter { get; }

    protected HlsSettings Settings { get; }

    protected CancellationToken Stopping => stopping.Token;

    public virtual ReadOnlyMemory<byte>? Segment(long number)
    {
        lock (Gate)
        {
            return Segmenter.Segment(number);
        }
    }

    public async Task<bool> ReadyAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = new(Settings.LongestWait, clock);
        using CancellationTokenSource leash =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        try
        {
            await ready.Task.WaitAsync(leash.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            TellNothingCameInTime(Settings.LongestWait.TotalSeconds);

            return false;
        }

        lock (Gate)
        {
            return Segmenter.HoldsASegment;
        }
    }

    internal void Start()
    {
        Task reading = ReadAsync();

        Life = BackgroundWork.Start(Logger, stopping.Token, () => reading, WhenItFails, Watched);
    }

    internal bool HasLapsed(DateTimeOffset now) => now - AskedAt >= Settings.Idle;

    internal void Asked()
    {
        lock (Gate)
        {
            askedAt = clock.GetUtcNow();
        }
    }

    internal void Close()
    {
        lock (Gate)
        {
            if (closed)
            {
                return;
            }

            closed = true;
        }

        expiry.Dispose();
        stopping.Cancel();
    }

    protected abstract Task ReadAsync();

    protected abstract void TellNothingCameInTime(double seconds);

    protected void SayTheEndCame() => ready.TrySetResult();

    protected void SayItBroke()
    {
        lock (Gate)
        {
            broke = true;
        }
    }

    protected void SayWhetherASegmentIsCut()
    {
        bool cut;

        lock (Gate)
        {
            cut = Segmenter.HoldsASegment;
        }

        if (cut)
        {
            ready.TrySetResult();
        }
    }

    private void Ring()
    {
        TimeSpan quiet = clock.GetUtcNow() - AskedAt;

        if (quiet >= Settings.Idle)
        {
            lapsed(this);

            return;
        }

        lock (Gate)
        {
            if (!closed)
            {
                expiry.Change(Settings.Idle - quiet, Timeout.InfiniteTimeSpan);
            }
        }
    }
}

internal readonly record struct HlsHolding(string Digest, Subject Watcher);

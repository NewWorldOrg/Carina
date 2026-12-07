using System.IO.Pipelines;

using Carina.Domain.Channels;
using Carina.Domain.Streaming;

using Puppis.Contracts;

namespace Carina.TestSupport;

public sealed class PipedSupply : ILiveSupply
{
    private readonly Lock gate = new();

    private readonly List<PipedTransportStream> opened = [];

    private readonly List<SessionId?> replacements = [];

    private int asked;

    private int givenUpOn;

    private int underWay;

    public int Asked => Volatile.Read(ref asked);

    public int GivenUpOn => Volatile.Read(ref givenUpOn);

    public IReadOnlyList<PipedTransportStream> Opened
    {
        get
        {
            lock (gate)
            {
                return [.. opened];
            }
        }
    }

    public IReadOnlyList<SessionId?> Replacing
    {
        get
        {
            lock (gate)
            {
                return [.. replacements];
            }
        }
    }

    public TaskCompletionSource? HeldUntil { get; set; }

    public async Task<bool> FeedAsync(byte[] bytes)
    {
        IReadOnlyList<PipedTransportStream> handed = Opened;

        return handed.Count > 0 && await handed[^1].WriteWhileOpenAsync(bytes);
    }

    public TaskCompletionSource? LettingGoOfAGivenUpOpening { get; set; }

    public LiveRefusal? Refusing { get; set; }

    public Exception? FailingToOpen { get; set; }

    public bool AsIfThereWereOneTuner { get; set; }

    public Dictionary<SessionId, long> DroppedOnTheWayIn { get; } = [];

    public bool DriverCannotBeAsked { get; set; }

    public Task<IReadOnlyDictionary<SessionId, long>> DroppedOnTheWayInAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyDictionary<SessionId, long>>(
            DriverCannotBeAsked ? new Dictionary<SessionId, long>() : new Dictionary<SessionId, long>(DroppedOnTheWayIn));

    public async Task<LiveSupplyStart> OpenAsync(
        NetworkId network,
        ServiceId service,
        SessionId? replacing,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref asked);

        lock (gate)
        {
            replacements.Add(replacing);
        }

        if (HeldUntil is { } held)
        {
            Interlocked.Increment(ref underWay);

            try
            {
                await held.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref givenUpOn);

                if (LettingGoOfAGivenUpOpening is { } lettingGo)
                {
                    await lettingGo.Task;
                }

                throw;
            }
            finally
            {
                Interlocked.Decrement(ref underWay);
            }
        }

        if (FailingToOpen is { } failure)
        {
            throw failure;
        }

        if (Refusing is { } why)
        {
            return LiveSupplyStart.Refused(why, "held back for the test.");
        }

        if (AsIfThereWereOneTuner && (Opened.Any(stream => !stream.Disposed) || Volatile.Read(ref underWay) > 0))
        {
            return LiveSupplyStart.Refused(
                LiveRefusal.NoTunerFree,
                "the one tuner of the test is held by a stream that has not been let go, or by an opening still under way.");
        }

        PipedTransportStream stream = new(network, service)
        {
            Supply = SessionId.Parse($"live-{network.Value}-{service.Value}"),
        };

        lock (gate)
        {
            opened.Add(stream);
        }

        return LiveSupplyStart.Opened(stream);
    }
}

public sealed class PipedTransportStream : ILiveTransportStream
{
    private readonly Pipe pipe = new();

    private readonly Lock gate = new();

    private bool completed;

    public PipedTransportStream(NetworkId network, ServiceId service)
    {
        Network = network;
        Service = service;
        Bytes = pipe.Reader.AsStream();
    }

    public NetworkId Network { get; }

    public ServiceId Service { get; }

    public SessionId Supply { get; init; }

    public Stream Bytes { get; }

    public LiveSupplyEnding? Ending { get; set; }

    public List<DateTimeOffset> HeldOpenUntil { get; } = [];

    public bool RefusingToBeHeldOpen { get; set; }

    public TaskCompletionSource? HeldFromBeingLetGo { get; set; }

    public bool Disposed => TimesLetGo > 0;

    public int TimesLetGo { get; private set; }

    public async Task WriteAsync(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        await pipe.Writer.WriteAsync(bytes);
    }

    public async Task<bool> WriteWhileOpenAsync(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        ValueTask<FlushResult> writing;

        lock (gate)
        {
            if (completed)
            {
                return false;
            }

            writing = pipe.Writer.WriteAsync(bytes);
        }

        await writing;

        return true;
    }

    public Task<bool> HoldOpenUntilAsync(DateTimeOffset until, CancellationToken cancellationToken)
    {
        HeldOpenUntil.Add(until);

        return Task.FromResult(!RefusingToBeHeldOpen);
    }

    public void NoMore() => Complete();

    public void Break(Exception why)
    {
        ArgumentNullException.ThrowIfNull(why);

        lock (gate)
        {
            if (completed)
            {
                return;
            }

            completed = true;
            pipe.Writer.Complete(why);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (HeldFromBeingLetGo is { } held)
        {
            await held.Task;
        }

        TimesLetGo++;
        Complete();
    }

    private void Complete()
    {
        lock (gate)
        {
            if (completed)
            {
                return;
            }

            completed = true;
            pipe.Writer.Complete();
        }
    }
}

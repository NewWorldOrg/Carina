using System.IO.Pipelines;
using System.Threading.Channels;

using Carina.Domain.Channels;
using Carina.Domain.Streaming;

namespace Carina.TestSupport;

public sealed class HeldTranscoders(ITranscodeBudget budget) : ILiveTranscoderFactory
{
    public const string NoCaptionStream =
        "Stream specifier ':p:1024:s:0' in filtergraph description [0:p:1024:s:0]null[c] matches no streams.";

    public const string NoPictureStream = "Stream map 'p:1024:v:0' matches no streams.";

    private readonly Lock gate = new();

    private readonly List<HeldTranscoder> raised = [];

    public int Started
    {
        get
        {
            lock (gate)
            {
                return raised.Count;
            }
        }
    }

    public IReadOnlyList<HeldTranscoder> Raised
    {
        get
        {
            lock (gate)
            {
                return [.. raised];
            }
        }
    }

    public TaskCompletionSource? HeldUntil { get; set; }

    public TranscoderFault? Failing { get; set; }

    public Exception? FailingToStart { get; set; }

    public bool WithoutACaptionStream { get; set; }

    public bool FindsNothingOnABriefProbe { get; set; }

    public bool FindsNothingOnAnyProbe { get; set; }

    public async Task<LiveTranscoderStart> StartAsync(
        ServiceId service,
        LiveProfile profile,
        VideoCodec format,
        SoundPlacement sound,
        StreamAttributes attributes,
        CaptionOutlet captions,
        LiveProbe probe,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(attributes);

        TranscodeClaim claim = budget.Claim(TranscodePurpose.Live);

        if (claim.Seat is not { } seat)
        {
            return LiveTranscoderStart.Refused(claim.Refusal!);
        }

        if (HeldUntil is { } held)
        {
            await held.Task.WaitAsync(cancellationToken);
        }

        if (FailingToStart is { } failure)
        {
            seat.Dispose();

            throw failure;
        }

        if (Failing is { } fault)
        {
            seat.Dispose();

            return LiveTranscoderStart.Failed(fault, "held back for the test.");
        }

        HeldTranscoder transcoder = new(service, profile, sound, attributes, captions, seat) { Format = format, Probing = probe };

        if (FindsNothingOnAnyProbe || (FindsNothingOnABriefProbe && probe is LiveProbe.Brief))
        {
            transcoder.RefuseForWantOfWhatTheServiceCarries();
        }
        else if (WithoutACaptionStream && captions is CaptionOutlet.Drawn)
        {
            transcoder.RefuseForWantOfACaptionStream();
        }

        lock (gate)
        {
            raised.Add(transcoder);
        }

        return LiveTranscoderStart.Started(transcoder);
    }
}

public sealed class HeldTranscoder : ILiveTranscoder
{
    private readonly Pipe pipe = new();

    private readonly TakingIn input = new();

    private readonly Stream output;

    private readonly Channel<LiveFrame> captions = Channel.CreateUnbounded<LiveFrame>();

    private readonly TaskCompletionSource<TranscoderExit> exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource probed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource<LiveStill> still = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly ITranscodeSeat seat;

    private bool completed;

    public HeldTranscoder(
        ServiceId service,
        LiveProfile profile,
        SoundPlacement sound,
        StreamAttributes attributes,
        CaptionOutlet captioned,
        ITranscodeSeat seat)
    {
        Service = service;
        Profile = profile;
        Sound = sound;
        Attributes = attributes;
        Captioned = captioned;
        this.seat = seat;
        output = pipe.Reader.AsStream();

        if (captioned is CaptionOutlet.None)
        {
            captions.Writer.TryComplete();
        }
    }

    public ServiceId Service { get; }

    public LiveProfile Profile { get; }

    public VideoCodec Format { get; init; } = VideoCodecs.Unasked;

    public LiveProbe Probing { get; init; } = LiveProbe.Brief;

    public SoundPlacement Sound { get; }

    public StreamAttributes Attributes { get; }

    public CaptionOutlet Captioned { get; }

    public LiveEncoderChoice Encoder { get; } = LiveEncoderChoice.Asked(LiveEncoder.Software);

    public Stream Input => Disposed ? throw new ObjectDisposedException(nameof(HeldTranscoder)) : input;

    public long TakenIn => input.TakenIn;

    public Exception? FailingToTake
    {
        get => input.Failing;
        set => input.Failing = value;
    }

    public TaskCompletionSource? TakesNothingUntil
    {
        get => input.HeldUntil;
        set => input.HeldUntil = value;
    }

    public bool InputClosed => input.Closed;

    public bool TakesNoNoticeOfBeingCalledOff
    {
        get => input.TakesNoNoticeOfBeingCalledOff;
        set => input.TakesNoNoticeOfBeingCalledOff = value;
    }

    public bool Taking => input.Taking;

    public bool DisposedWhileTaking { get; private set; }

    public Stream Output => Disposed ? throw new ObjectDisposedException(nameof(HeldTranscoder)) : output;

    public ChannelReader<LiveFrame> Captions => captions.Reader;

    public Task<TranscoderExit> Completion => exit.Task;

    public Task Probed => probed.Task;

    public Task<LiveStill> Still => still.Task;

    public Exception? FailingToStop { get; set; }

    public bool OutputOutlivesIt { get; set; }

    public TaskCompletionSource? FinishesWhen { get; set; }

    public bool Disposed { get; private set; }

    public async Task WriteAsync(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        await pipe.Writer.WriteAsync(bytes);
    }

    public void Draw(LiveFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        captions.Writer.TryWrite(frame);
    }

    public void NoMoreCaptions() => captions.Writer.TryComplete();

    public void Probe() => probed.TrySetResult();

    public void Show(LiveStill made) => still.TrySetResult(made);

    public void NoMore()
    {
        Complete();
        captions.Writer.TryComplete();
        exit.TrySetResult(TranscoderExit.Finished());
    }

    public void Break(Exception why)
    {
        ArgumentNullException.ThrowIfNull(why);

        still.TrySetResult(LiveStill.Missing("the transcoder ended without writing a still."));
        completed = true;
        pipe.Writer.Complete(why);
        captions.Writer.TryComplete();
        exit.TrySetResult(TranscoderExit.Finished());
    }

    public void Fail(int exitCode, string complaint)
    {
        Complete();
        captions.Writer.TryComplete();
        exit.TrySetResult(TranscoderExit.Refused(exitCode, complaint));
    }

    public void RefuseForWantOfACaptionStream()
    {
        Complete();
        captions.Writer.TryComplete();
        exit.TrySetResult(TranscoderExit.Refused(234, HeldTranscoders.NoCaptionStream));
    }

    public void RefuseForWantOfWhatTheServiceCarries()
    {
        Complete();
        captions.Writer.TryComplete();
        exit.TrySetResult(TranscoderExit.Refused(
            234,
            Captioned is CaptionOutlet.Drawn ? HeldTranscoders.NoCaptionStream : HeldTranscoders.NoPictureStream));
    }

    public async ValueTask DisposeAsync()
    {
        if (Disposed)
        {
            return;
        }

        Disposed = true;
        DisposedWhileTaking = input.Taking;
        Complete();
        captions.Writer.TryComplete();
        exit.TrySetResult(TranscoderExit.CalledOff(string.Empty));

        if (FinishesWhen is { } finishing)
        {
            await finishing.Task;
        }

        seat.Dispose();

        if (FailingToStop is { } failure)
        {
            throw failure;
        }
    }

    private void Complete()
    {
        still.TrySetResult(LiveStill.Missing("the transcoder ended without writing a still."));

        if (completed || OutputOutlivesIt)
        {
            return;
        }

        completed = true;
        pipe.Writer.Complete();
    }

    private sealed class TakingIn : Stream
    {
        private long takenIn;

        private int taking;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        internal long TakenIn => Interlocked.Read(ref takenIn);

        internal Exception? Failing { get; set; }

        internal TaskCompletionSource? HeldUntil { get; set; }

        internal bool Closed { get; private set; }

        internal bool TakesNoNoticeOfBeingCalledOff { get; set; }

        internal bool Taking => Volatile.Read(ref taking) is not 0;

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => Write(new ReadOnlySpan<byte>(buffer, offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Failing is { } refusing)
            {
                throw refusing;
            }

            Interlocked.Add(ref takenIn, buffer.Length);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref taking);

            try
            {
                if (HeldUntil is { } held)
                {
                    await (TakesNoNoticeOfBeingCalledOff ? held.Task : held.Task.WaitAsync(cancellationToken));
                }

                Write(buffer.Span);
            }
            finally
            {
                Interlocked.Decrement(ref taking);
            }
        }

        protected override void Dispose(bool disposing)
        {
            Closed = true;

            base.Dispose(disposing);
        }
    }
}

namespace Carina.Domain.Recordings;

public enum RecordingDisposalRefusal
{
    NoSuchRecording = 1,

    StillBeingWritten = 2,

    BeingEncoded = 3,

    BeingMoved = 4,

    AlreadyBeingThrownAway = 5,

    DiskOutOfReach = 6,
}

public sealed class RecordingDisposal : IDisposable
{
    private readonly IDisposable? held;

    private RecordingDisposal(
        Recording? recording,
        bool noFileIsExpectedOnItsDisk,
        RecordingDisposalRefusal? refusal,
        IDisposable? held)
    {
        Recording = recording;
        NoFileIsExpectedOnItsDisk = noFileIsExpectedOnItsDisk;
        Refusal = refusal;
        this.held = held;
    }

    public Recording? Recording { get; }

    public bool NoFileIsExpectedOnItsDisk { get; }

    public RecordingDisposalRefusal? Refusal { get; }

    public static RecordingDisposal Of(Recording recording, bool noFileIsExpectedOnItsDisk, IDisposable held)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(held);

        return new RecordingDisposal(recording, noFileIsExpectedOnItsDisk, null, held);
    }

    public static RecordingDisposal Refused(RecordingDisposalRefusal refusal)
        => Enum.IsDefined(refusal)
            ? new RecordingDisposal(null, false, refusal, null)
            : throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A refusal names why the recording stays.");

    public void Dispose() => held?.Dispose();
}

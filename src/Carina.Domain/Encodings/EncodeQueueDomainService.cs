using Carina.Domain.Recordings;

namespace Carina.Domain.Encodings;

public sealed record EncodeJobAsked(RecordingId RecordingId, bool MakeItAgain);

public enum EncodeQueueRefusal
{
    NoSuchDestination = 1,

    DestinationRetired = 2,

    NoSuchProfile = 3,

    ProfileRetired = 4,

    NoSuchRecording = 5,

    RecordingStillBeingWritten = 6,

    RecordingFailed = 7,

    AlreadyInTheQueue = 8,

    AlreadyEncoded = 9,
}

public sealed record EncodeQueueing
{
    private EncodeQueueing(EncodeJob? job, EncodeQueueRefusal? refusal, Recording? recording, EncodeJob? earlier)
    {
        Job = job;
        Refusal = refusal;
        Recording = recording;
        Earlier = earlier;
    }

    public EncodeJob? Job { get; }

    public EncodeQueueRefusal? Refusal { get; }

    public Recording? Recording { get; }

    public EncodeJob? Earlier { get; }

    internal static EncodeQueueing Queued(EncodeJob job) => new(job, null, null, null);

    internal static EncodeQueueing Refused(EncodeQueueRefusal refusal, Recording? recording = null, EncodeJob? earlier = null)
        => new(null, refusal, recording, earlier);
}

public sealed class EncodeQueueDomainService(IEncodeJobRepository jobs, IRecordingDirectory recordings)
{
    public async Task<EncodeQueueing> QueueAsync(
        EncodeJobAsked asked,
        EncodeSetRows rows,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(rows);

        if (await recordings.FindAsync(asked.RecordingId, cancellationToken) is not { } recording)
        {
            return EncodeQueueing.Refused(EncodeQueueRefusal.NoSuchRecording);
        }

        if (Unencodable(recording) is { } unencodable)
        {
            return EncodeQueueing.Refused(unencodable, recording);
        }

        IReadOnlyList<EncodeJob> earlier = await jobs.ListForRecordingAsync(recording.Id, cancellationToken);

        if (earlier.FirstOrDefault(job => !job.HasEnded) is { } underway)
        {
            return EncodeQueueing.Refused(EncodeQueueRefusal.AlreadyInTheQueue, recording, underway);
        }

        if (!asked.MakeItAgain && earlier.LastOrDefault(job => job.Status is EncodeJobStatus.Completed) is { } made)
        {
            return EncodeQueueing.Refused(EncodeQueueRefusal.AlreadyEncoded, recording, made);
        }

        return EncodeQueueing.Queued(Queued(asked.MakeItAgain, recording, rows.Profile, rows.Destination, at));
    }

    private static EncodeQueueRefusal? Unencodable(Recording recording) => recording.Encodability switch
    {
        RecordingEncodability.StillBeingWritten => EncodeQueueRefusal.RecordingStillBeingWritten,
        RecordingEncodability.Failed => EncodeQueueRefusal.RecordingFailed,
        _ => null,
    };

    private static EncodeJob Queued(
        bool makeItAgain,
        Recording recording,
        EncodeProfile profile,
        EncodeDestination destination,
        DateTime at)
        => makeItAgain
            ? EncodeJob.QueueAgain(EncodeJobId.New(), recording.Id, profile.Id, destination.Id, destination.OutputRoot, at)
            : EncodeJob.Queue(EncodeJobId.New(), recording.Id, profile.Id, destination.Id, destination.OutputRoot, at);
}

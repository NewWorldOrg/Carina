using System.ComponentModel;

using Carina.Api.Services;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Thumbnails;

using RecordedProgramme = Carina.Domain.Recordings.Recording;

namespace Carina.Api.Responder.Recordings;

public sealed record RecordingReconciliationResponder(
    bool SizeObserved,
    long? FileSizeBytes,
    DateTime? ObservedAt,
    long WrittenDurationMs,
    RecordingWindowResponder ExpectedWindow,
    double Coverage,
    bool StoppedUnasked);

public sealed record DropBucketResponder(int Second, long Continuity, long Scrambled);

public sealed record PcrReanchorResponder(int Second, long Before, long After);

public sealed record RecordingPositionsResponder(
    bool Located,
    long? AnchorPcr,
    IReadOnlyList<DropBucketResponder> Buckets,
    IReadOnlyList<PcrReanchorResponder> Reanchors);

public sealed record RecordingMoveResponder(
    string To,
    RecordingMoveState State,
    RecordingMoveFailure? Reason,
    [property: Description(RecordingMoveResponder.WhichDiskItLeaves)] string From,
    [property: Description(RecordingMoveResponder.WhenItIsStopping)] bool Stopping)
{
    public const string WhichDiskItLeaves = "The name of the disk the recording is moved from.";

    public const string WhenItIsStopping =
        "Whether the move was asked to stop and is still being put away. The move goes from the answer once it is.";

    public static RecordingMoveResponder? Of(RecordingMoveStanding? move)
        => move is null
            ? null
            : new RecordingMoveResponder(move.To.Value, move.State, move.Reason, move.From.Value, move.Stopping);
}

public sealed record RecordingDetailResponder(
    RecordingResponder Recording,
    RecordingReconciliationResponder Reconciliation,
    IReadOnlyList<RecordingInterruptionResponder> Interruptions,
    RecordingPositionsResponder Positions,
    RecordingMoveResponder? Move)
{
    internal static double CoverageOf(RecordedProgramme recording)
    {
        long window = (recording.ExpectedWindowEnd - recording.ExpectedWindowStart).Ticks;

        if (window <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(recording),
                window,
                "A recording window ends after it starts, so there is a window to have covered part of.");
        }

        return (double)(recording.WrittenDurationMs * TimeSpan.TicksPerMillisecond) / window;
    }

    public static RecordingDetailResponder Of(RecordingSeen seen)
    {
        ArgumentNullException.ThrowIfNull(seen);

        RecordedProgramme recording = seen.Recording;
        RecordingWindowResponder window = RecordingResponder.Window(recording);

        return new RecordingDetailResponder(
            RecordingResponder.Of(seen),
            new RecordingReconciliationResponder(
                recording.FileSizeObserved is not null,
                recording.FileSizeObserved,
                recording.ObservedAt,
                recording.WrittenDurationMs,
                window,
                CoverageOf(recording),
                recording.AbortedAt is null && !recording.IsInFlight),
            [
                .. recording.Interruptions.Select(interruption => new RecordingInterruptionResponder(
                    interruption.Fault,
                    interruption.OccurredAt,
                    interruption.ResumedAt)),
            ],
            new RecordingPositionsResponder(
                recording.Positions.Located,
                recording.Positions.AnchorPcr,
                [
                    .. recording.Positions.Buckets.Select(bucket => new DropBucketResponder(
                        bucket.Second,
                        bucket.Continuity,
                        bucket.Scrambled)),
                ],
                [
                    .. recording.Positions.Reanchors.Select(reanchor => new PcrReanchorResponder(
                        reanchor.Second,
                        reanchor.Before,
                        reanchor.After)),
                ]),
            RecordingMoveResponder.Of(seen.Move));
    }
}

public sealed record RecordingStopResponder(
    bool StopWasAsked,
    bool StillWriting,
    string Reason,
    DateTime AskedAt,
    RecordingDetailResponder Recording)
{
    public static RecordingStopResponder Of(RecordingStopAsked asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return new RecordingStopResponder(
            true,
            asked.Seen.Recording.IsInFlight,
            asked.Reason.Value,
            asked.AskedAt,
            RecordingDetailResponder.Of(asked.Seen));
    }
}

public sealed record ThumbnailRemakeResponder(
    ThumbnailRemake Remake,
    RecordingThumbnailResponder Thumbnail)
{
    public static ThumbnailRemakeResponder Of(ThumbnailRemade remade)
    {
        ArgumentNullException.ThrowIfNull(remade);

        return new ThumbnailRemakeResponder(
            remade.Remake,
            new RecordingThumbnailResponder(
                remade.Recording.ThumbnailState,
                remade.Recording.ThumbnailFault,
                remade.Recording.ThumbnailShowsAnUnfinishedRecording));
    }
}

using System.ComponentModel;

using Carina.Api.Responder.Epg;
using Carina.Api.Services;
using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Viewing;

namespace Carina.Api.Responder.Recordings;

public sealed record RecordingProgrammeResponder(
    int NetworkId,
    int ServiceId,
    int EventId,
    DateTime StartsAt,
    string Name,
    string Summary,
    string Extended,
    AudioMode Audio,
    int Sounds,
    IReadOnlyList<ProgrammeGenreResponder> Genres,
    DateTime CapturedAt);

public sealed record RecordingBroadcastGroupResponder(string? Key, BroadcastGroupRole Role);

public sealed record RecordingWindowResponder(DateTime Start, DateTime End, long DurationMs);

public sealed record RecordingDropsResponder(
    QualityLevel Quality,
    QualityLevel ScrambleQuality,
    bool CcMeasured,
    long? CcDroppedPackets,
    long? CcTotalPackets,
    long? ScrambledPackets,
    long? EovfCount,
    DateTime? MeasuredUpdatedAt);

public sealed record RecordingEncodeResponder(EncodeStanding Standing, bool WhenRecorded);

public sealed record RecordingThumbnailResponder(
    ThumbnailState State,
    ThumbnailFault? Fault,
    bool ShowsAnUnfinishedRecording);

public sealed record RecordingFaultResponder(
    RecordingFault Fault,
    TuneFailureKind? TuneFailure,
    string Note,
    DateTime NoticedAt);

public sealed record RecordingUnfinishedDeletionResponder(DateTime LeftBehindAt, int? FilesLeft)
{
    public static RecordingUnfinishedDeletionResponder? Of(Recording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return recording.LeftBehindAt is { } at
            ? new RecordingUnfinishedDeletionResponder(at, recording.FilesLeftBehind)
            : null;
    }
}

public sealed record RecordingInterruptionResponder(
    RecordingFault Fault,
    DateTime OccurredAt,
    DateTime? ResumedAt);

public sealed record RecordingGapResponder(DateTime From, DateTime Until, double Seconds, double AtSecond)
{
    public static IReadOnlyList<RecordingGapResponder> Of(Recording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        IReadOnlyList<RecordingSeam> seams = RecordingGap.SeamsIn(recording.StartedAtActual, recording.Gaps);

        return
        [
            .. recording.Gaps.Select((gap, index) => new RecordingGapResponder(
                gap.From,
                gap.Until,
                gap.Lasts.TotalSeconds,
                seams[index].From.TotalSeconds)),
        ];
    }
}

public sealed record RecordingMoveMarkResponder(
    string To,
    RecordingMoveState State,
    [property: Description(RecordingMoveResponder.WhichDiskItLeaves)] string From)
{
    public static RecordingMoveMarkResponder? Of(RecordingMoveStanding? move)
        => move is null ? null : new RecordingMoveMarkResponder(move.To.Value, move.State, move.From.Value);
}

public sealed record RecordingResponder(
    string Id,
    Guid? ReservationId,
    RecordingProgrammeResponder Programme,
    RecordingStanding Standing,
    RecordingOutcome? Outcome,
    IReadOnlyList<RecordingFaultResponder> OutcomeDetail,
    DateTime StartedAt,
    DateTime? StoppedAt,
    DateTime? AbortedAt,
    RecordingWindowResponder ExpectedWindow,
    DateTime PromisedWindowEnd,
    long WrittenDurationMs,
    int ResumeCount,
    long? FileSizeBytes,
    DateTime? ObservedAt,
    string OutputRoot,
    string FileName,
    string? TunerDeviceId,
    RecordingDropsResponder Drops,
    RecordingThumbnailResponder Thumbnail,
    RecordingBroadcastGroupResponder BroadcastGroup,
    RecordingEncodeResponder Encode,
    RecordingUnfinishedDeletionResponder? UnfinishedDeletion,
    bool LeftScrambled,
    DateTime? DescrambledAt,
    IReadOnlyList<RecordingGapResponder> Gaps,
    long MissedMs,
    [property: Description(RecordingResponder.HowFarTheViewerWatched)] double? WatchedPositionSec,
    [property: Description(RecordingResponder.WhereItIsBeingMoved)] RecordingMoveMarkResponder? Move)
{
    public const string HowFarTheViewerWatched =
        "How many seconds into the recording the signed-in viewer got to, as the position a player reports keeps it "
        + "and as the playback plan's resumeAtSec gives it back. Null for a recording this viewer has not watched.";

    public const string WhereItIsBeingMoved =
        "The disks this recording is being moved from and to, and whether that move waits, is under way or failed. Null "
        + "for a recording nobody asked to move and for one whose move is done.";

    public static RecordingResponder Of(RecordingSeen seen)
    {
        ArgumentNullException.ThrowIfNull(seen);

        Recording recording = seen.Recording;
        RecordingQuality quality = RecordingQuality.Of(recording, seen.Quality);

        return new RecordingResponder(
            recording.Id.Wire,
            recording.ReservationId?.Value,
            new RecordingProgrammeResponder(
                recording.NetworkId.Value,
                recording.ServiceId.Value,
                recording.EventId.Value,
                recording.ProgrammeStartsAt,
                recording.SnapshotName,
                recording.SnapshotSummary,
                recording.SnapshotExtended,
                recording.SnapshotAudio,
                recording.SnapshotSounds,
                [.. recording.SnapshotGenres.Select(ProgrammeGenreResponder.Of)],
                recording.CapturedAt),
            recording.IsInFlight ? RecordingStanding.InFlight : RecordingStanding.Ended,
            recording.Outcome,
            [.. recording.OutcomeDetail.Select(detail => new RecordingFaultResponder(
                detail.Fault,
                detail.TuneFailure,
                detail.Note,
                detail.NoticedAt))],
            recording.StartedAtActual,
            recording.StoppedAtActual,
            recording.AbortedAt,
            Window(recording),
            recording.PromisedWindowEnd,
            recording.WrittenDurationMs,
            recording.ResumeCount,
            recording.FileSizeObserved,
            recording.ObservedAt,
            recording.OutputRoot.Value,
            recording.FileName.Value,
            recording.TunerDeviceId?.Value,
            new RecordingDropsResponder(
                quality.Overall,
                quality.Scrambled,
                recording.Counters.Measured,
                recording.Counters.Dropped,
                recording.Counters.Total,
                recording.ScrambledPackets,
                recording.Counters.Measured ? recording.EovfCount : null,
                recording.MeasuredUpdatedAt),
            new RecordingThumbnailResponder(
                recording.ThumbnailState,
                recording.ThumbnailFault,
                recording.ThumbnailShowsAnUnfinishedRecording),
            new RecordingBroadcastGroupResponder(
                recording.BroadcastGroupKey?.Value,
                recording.BroadcastGroupRole),
            new RecordingEncodeResponder(seen.Encode, recording.EncodeWhenRecorded),
            RecordingUnfinishedDeletionResponder.Of(recording),
            recording.LeftScrambled,
            recording.DescrambledAt,
            RecordingGapResponder.Of(recording),
            recording.MissedMs,
            seen.Watched?.Position.TotalSeconds,
            RecordingMoveMarkResponder.Of(seen.Move));
    }

    internal static RecordingWindowResponder Window(Recording recording)
        => new(
            recording.ExpectedWindowStart,
            recording.ExpectedWindowEnd,
            (long)(recording.ExpectedWindowEnd - recording.ExpectedWindowStart).TotalMilliseconds);
}

public sealed record RecordingListResponder(
    IReadOnlyList<RecordingResponder> Items,
    int Total,
    int CurrentPage,
    int LastPage,
    int PerPage,
    string? Next)
{
    public static RecordingListResponder Of(RecordingPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        PaginatedList<Recording> found = page.Found;

        return new RecordingListResponder(
            [
                .. found.Items.Select(recording => RecordingResponder.Of(
                    new RecordingSeen(
                        recording,
                        page.Encoding.For(recording.Id),
                        page.Quality,
                        page.Watched?.GetValueOrDefault(recording.Id),
                        RecordingMoveStanding.Of(page.Moves?.GetValueOrDefault(recording.Id))))),
            ],
            found.Total,
            found.CurrentPage,
            found.LastPage,
            found.PerPage,
            page.Next?.Wire);
    }
}

using Carina.Domain.Base;
using Carina.Domain.Channels;

namespace Carina.Domain.Recordings;

public enum RecordingFault
{
    TuneFailed = 1,

    RefusedByDiskPrecheck = 2,

    DiskExhausted = 3,

    DriverLost = 4,

    DrainGraceExpired = 5,

    StoppedByHand = 6,

    TunerContended = 7,

    ScramblingUnresolved = 8,

    ShortOfTheWindow = 9,

    NothingLanded = 10,

    SizeUnobserved = 11,

    StoppedUnasked = 12,

    LighterThanTheStream = 13,

    HeavierThanTheStream = 14,

    EndStillUndecided = 15,

    LeftRunningUnwatched = 16,

    DriverReplaced = 17,

    StorageUnavailable = 18,

    FixedDiskNotFound = 19,

    FixedDiskUnmeasured = 20,

    FixedDiskNotWritable = 21,

    FixedDiskShortOfRoom = 22,

    FixedDiskStartUnanswered = 23,

    UnconfirmedByDiskPrecheck = 24,
}

public sealed record OutcomeDetail(RecordingFault Fault, TuneFailureKind? TuneFailure, string Note, DateTime NoticedAt)
{
    public RecordingFault Fault { get; } = RecordingFaults.Named(Fault);

    public TuneFailureKind? TuneFailure { get; } = RecordingFaults.NamedTuneFailure(TuneFailure);

    public DateTime NoticedAt { get; } = UtcTimes.Required(NoticedAt, nameof(NoticedAt));
}

public sealed record Interruption(RecordingFault Fault, DateTime OccurredAt, DateTime? ResumedAt)
{
    public RecordingFault Fault { get; } = RecordingFaults.Named(Fault);

    public DateTime OccurredAt { get; } = UtcTimes.Required(OccurredAt, nameof(OccurredAt));

    public DateTime? ResumedAt { get; } = RecordingFaults.NotBefore(
        UtcTimes.Optional(ResumedAt, nameof(ResumedAt)),
        UtcTimes.Required(OccurredAt, nameof(OccurredAt)));

    public bool IsOpen => ResumedAt is null;
}

public static class RecordingFaults
{
    public static readonly IReadOnlyList<RecordingFault> ThatCanInterrupt =
    [
        RecordingFault.TuneFailed,
        RecordingFault.RefusedByDiskPrecheck,
        RecordingFault.DiskExhausted,
        RecordingFault.DriverLost,
        RecordingFault.DrainGraceExpired,
        RecordingFault.StoppedByHand,
        RecordingFault.TunerContended,
        RecordingFault.ScramblingUnresolved,
        RecordingFault.LeftRunningUnwatched,
        RecordingFault.DriverReplaced,
        RecordingFault.StorageUnavailable,
        RecordingFault.UnconfirmedByDiskPrecheck,
    ];

    public static readonly IReadOnlyList<RecordingFault> ThatExplainTheWindow =
    [
        RecordingFault.EndStillUndecided,
    ];

    public static readonly IReadOnlyList<RecordingFault> ThatExplainTheDisk =
    [
        RecordingFault.FixedDiskNotFound,
        RecordingFault.FixedDiskUnmeasured,
        RecordingFault.FixedDiskNotWritable,
        RecordingFault.FixedDiskShortOfRoom,
        RecordingFault.FixedDiskStartUnanswered,
    ];

    public static readonly IReadOnlyList<RecordingFault> ThatReachedTheTuner =
    [
        RecordingFault.TuneFailed,
        RecordingFault.DriverLost,
        RecordingFault.TunerContended,
        RecordingFault.ScramblingUnresolved,
    ];

    public static readonly IReadOnlyList<RecordingFault> ThatNobodyWatched =
    [
        RecordingFault.LeftRunningUnwatched,
        RecordingFault.DriverReplaced,
    ];

    public static bool CutShortOnlyByHand(RecordingOutcome? outcome, IReadOnlyCollection<RecordingFault> faults)
        => outcome is RecordingOutcome.Truncated
            && faults.Any(fault => fault is RecordingFault.StoppedByHand)
            && faults.All(fault => fault is RecordingFault.StoppedByHand || ThatExplainTheDisk.Contains(fault));

    public static RecordingFault OfTheFixedDiskPassedOver(DiskPassedOver because)
        => because switch
        {
            DiskPassedOver.NotFound => RecordingFault.FixedDiskNotFound,
            DiskPassedOver.Unmeasured => RecordingFault.FixedDiskUnmeasured,
            DiskPassedOver.NotWritable => RecordingFault.FixedDiskNotWritable,
            DiskPassedOver.ShortOfRoom => RecordingFault.FixedDiskShortOfRoom,
            DiskPassedOver.StartUnanswered => RecordingFault.FixedDiskStartUnanswered,
            _ => throw new ArgumentOutOfRangeException(nameof(because), because, "A disk is passed over for one of the five reasons."),
        };

    public static IReadOnlyList<RecordingFault> OfTheFileAsWeighed(long? fileSizeBytes)
        => fileSizeBytes switch
        {
            null => [RecordingFault.SizeUnobserved],
            0 => [RecordingFault.NothingLanded],
            _ => [],
        };

    public static long? SizeAsWeighed(long? fileSizeObserved, IEnumerable<OutcomeDetail> detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        return detail.Any(noted => noted.Fault is RecordingFault.SizeUnobserved) ? null : fileSizeObserved;
    }

    public static bool MayHaveLeftAFile(
        long? fileSizeObserved,
        long writtenDurationMs,
        long? packetsCounted,
        IReadOnlyCollection<OutcomeDetail> detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        return SizeAsWeighed(fileSizeObserved, detail) is not null
            || writtenDurationMs > 0
            || packetsCounted > 0
            || detail.Any(noted => ThatNobodyWatched.Contains(noted.Fault));
    }

    public static IReadOnlyList<RecordingFault> OfAFullDisk(long? fileSizeBytes)
        => [RecordingFault.DiskExhausted, .. OfTheFileAsWeighed(fileSizeBytes)];

    public static IReadOnlyList<RecordingFault> OfWhatWasLeftScrambled(QualityLevel leftScrambled)
        => leftScrambled is QualityLevel.Warning or QualityLevel.MayNotBeWatchable
            ? [RecordingFault.ScramblingUnresolved]
            : [];

    internal static RecordingFault BreaksARecording(RecordingFault fault)
        => ThatCanInterrupt.Contains(Named(fault))
            ? fault
            : throw new ArgumentOutOfRangeException(
                nameof(fault),
                fault,
                $"A recording breaks on something that happens while it runs, and {fault} is only known once it has ended.");

    internal static RecordingFault Named(RecordingFault fault)
        => Enum.IsDefined(fault)
            ? fault
            : throw new ArgumentOutOfRangeException(nameof(fault), fault, "A fault is one the ledger holds.");

    internal static TuneFailureKind? NamedTuneFailure(TuneFailureKind? kind)
        => kind is null || Enum.IsDefined(kind.Value)
            ? kind
            : throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "A tune failure is one of the four kinds.");

    internal static DateTime? NotBefore(DateTime? resumedAt, DateTime occurredAt)
        => resumedAt is null || resumedAt >= occurredAt
            ? resumedAt
            : throw new ArgumentException(
                "A recording resumes after it was interrupted.",
                nameof(resumedAt));
}

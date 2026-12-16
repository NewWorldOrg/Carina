using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Recordings;

namespace Carina.Domain.Reservations;

public enum ReservationEndingKind
{
    Competing = 1,

    Missed = 2,

    TuneFailure = 3,

    RecordingFailure = 4,
}

public sealed record ReservationEnding
{
    public ReservationEnding(
        ReservationEndingKind kind,
        TuneFailureKind? tuneFailure,
        RetryGiveUp? gaveUpBecause,
        Guid? recordedInstead,
        string? recordedInsteadTitle,
        DateTime at)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A reservation ends without a recording for one of the four reasons.");
        }

        if (tuneFailure is { } named && !Enum.IsDefined(named))
        {
            throw new ArgumentOutOfRangeException(nameof(tuneFailure), tuneFailure, "A tune failure is one of the four kinds.");
        }

        if (gaveUpBecause is { } reason && !Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(gaveUpBecause), gaveUpBecause, "Giving up names one of the reasons there are.");
        }

        if (kind is ReservationEndingKind.TuneFailure && tuneFailure is null)
        {
            throw new ArgumentException("An ending at the tuner says which of the four failures it was.", nameof(tuneFailure));
        }

        if (gaveUpBecause is { } given && KindOfGivingUp(given) != kind)
        {
            throw new ArgumentException(
                "Giving up on a tune failure that would not pass ends at the tuner, and giving up for any other reason ends as a failure to record.",
                nameof(gaveUpBecause));
        }

        RefuseWhatWasRecordedInsteadUnlessTheContestWasLost(kind, recordedInstead, recordedInsteadTitle);

        Kind = kind;
        TuneFailure = tuneFailure;
        GaveUpBecause = gaveUpBecause;
        RecordedInstead = recordedInstead;
        RecordedInsteadTitle = recordedInsteadTitle;
        At = UtcTimes.Required(at, nameof(at));
    }

    public ReservationEndingKind Kind { get; }

    public TuneFailureKind? TuneFailure { get; }

    public RetryGiveUp? GaveUpBecause { get; }

    public Guid? RecordedInstead { get; }

    public string? RecordedInsteadTitle { get; }

    public DateTime At { get; }

    public static ReservationEnding? Of(
        Reservation reservation,
        ReservationOutcomeKind settled,
        IReadOnlyList<ReservationOutcome> lines,
        Reservation? recordedInstead,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(lines);

        return settled switch
        {
            ReservationOutcomeKind.Competing => new ReservationEnding(
                ReservationEndingKind.Competing,
                null,
                null,
                recordedInstead?.Id.Value,
                recordedInstead?.SnapshotName,
                at),
            ReservationOutcomeKind.RecordingFailure when reservation.RecordingOutcome is RecordingOutcome.Failed
                => new ReservationEnding(ReservationEndingKind.RecordingFailure, null, null, null, null, at),
            ReservationOutcomeKind.Missed => AfterTheStartsThatWereTried(lines, at),
            _ => null,
        };
    }

    private static ReservationEnding AfterTheStartsThatWereTried(IReadOnlyList<ReservationOutcome> lines, DateTime at)
    {
        ReservationOutcome? gaveUp = lines
            .Where(line => line.Kind is ReservationOutcomeKind.GaveUpRetrying)
            .MaxBy(line => line.OccurredAt);
        TuneFailureKind? lastTuneFailure = lines
            .Where(line => line.Kind is ReservationOutcomeKind.TuneFailure or ReservationOutcomeKind.Retried)
            .Where(line => line.TuneFailure is not null)
            .MaxBy(line => line.OccurredAt)?.TuneFailure;

        if (gaveUp?.GaveUpBecause is { } reason)
        {
            return reason is RetryGiveUp.NotTransient
                ? new ReservationEnding(ReservationEndingKind.TuneFailure, gaveUp.TuneFailure, reason, null, null, at)
                : new ReservationEnding(ReservationEndingKind.RecordingFailure, lastTuneFailure, reason, null, null, at);
        }

        return lastTuneFailure is { } failure
            ? new ReservationEnding(ReservationEndingKind.TuneFailure, failure, null, null, null, at)
            : new ReservationEnding(ReservationEndingKind.Missed, null, null, null, null, at);
    }

    private static ReservationEndingKind KindOfGivingUp(RetryGiveUp reason)
        => reason is RetryGiveUp.NotTransient ? ReservationEndingKind.TuneFailure : ReservationEndingKind.RecordingFailure;

    private static void RefuseWhatWasRecordedInsteadUnlessTheContestWasLost(
        ReservationEndingKind kind,
        Guid? recordedInstead,
        string? title)
    {
        if (recordedInstead is not null && kind is not ReservationEndingKind.Competing)
        {
            throw new ArgumentException(
                "Only a reservation that lost a contest names what was recorded instead.",
                nameof(recordedInstead));
        }

        if ((recordedInstead is null) != (title is null))
        {
            throw new ArgumentException(
                "What was recorded instead is named by its reservation and its title together.",
                nameof(title));
        }

        if (recordedInstead == Guid.Empty)
        {
            throw new ArgumentException("What was recorded instead names a reservation.", nameof(recordedInstead));
        }

        if (title is { Length: > Reservation.NameMaxLength })
        {
            throw new ArgumentException(
                $"The title of what was recorded instead is at most {Reservation.NameMaxLength} characters.",
                nameof(title));
        }
    }
}

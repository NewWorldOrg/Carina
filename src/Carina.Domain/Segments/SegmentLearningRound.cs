using Carina.Domain.Base;

namespace Carina.Domain.Segments;

public sealed class SegmentLearningRound
{
    public static readonly TimeSpan DueAt = TimeSpan.FromHours(3);

    private SegmentLearningRound()
    {
    }

    public DateOnly Day { get; private set; }

    public DateTime TakenAt { get; private set; }

    public SegmentTrainingOutcome Outcome { get; private set; }

    public int? Version { get; private set; }

    public LearningFigures? Figures { get; private set; }

    public static bool IsKept(SegmentTrainingOutcome outcome) => outcome is not SegmentTrainingOutcome.Stopped;

    public static bool IsRead(SegmentTrainingOutcome outcome)
        => outcome is not (SegmentTrainingOutcome.NothingNew or SegmentTrainingOutcome.Failed or SegmentTrainingOutcome.Stopped);

    public static SegmentLearningRound Rehydrate(DateOnly day, DateTime takenAt, SegmentTrainingOutcome outcome, int? version = null, LearningFigures? figures = null)
    {
        DateTime taken = UtcTimes.Required(takenAt, nameof(takenAt));

        if (DayOf(taken) < day)
        {
            throw new ArgumentException("A round is taken no earlier than the day it is for.", nameof(takenAt));
        }

        if (!Enum.IsDefined(outcome) || !IsKept(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A round that stopped partway is taken again, not kept as finished.");
        }

        if (version < SegmentModelVersion.FirstNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(version), version, "A version is numbered from the first.");
        }

        if ((outcome is SegmentTrainingOutcome.Adopted or SegmentTrainingOutcome.WentBack) != (version is not null))
        {
            throw new ArgumentException("A round names a version exactly when it made one.", nameof(version));
        }

        if ((IsRead(outcome) && outcome is not SegmentTrainingOutcome.NothingToLearnFrom) != (figures is not null))
        {
            throw new ArgumentException("A round keeps figures exactly when it tried what it learned.", nameof(figures));
        }

        return new SegmentLearningRound
        {
            Day = day,
            TakenAt = taken,
            Outcome = outcome,
            Version = version,
            Figures = figures,
        };
    }

    public static DateOnly DayOf(DateTime at)
        => DateOnly.FromDateTime(JapanTimeZone.FromUtc(UtcTimes.Required(at, nameof(at))) - DueAt);

    public static bool HasNews(DateTime? lastRead, DateTime? lastChanged) => lastRead is not DateTime since || lastChanged > since;
}

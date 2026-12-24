namespace Carina.Domain.Segments;

public enum SegmentTrainingOutcome
{
    NothingNew = 1,

    NothingToLearnFrom = 2,

    NotYet = 3,

    Adopted = 4,

    Unchanged = 5,

    WentBack = 6,

    Failed = 7,

    Stopped = 8,
}

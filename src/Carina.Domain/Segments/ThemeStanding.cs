namespace Carina.Domain.Segments;

public enum LearnedUse
{
    Preparing = 1,

    InUse = 2,

    Paused = 3,
}

public sealed record ThemeStanding(LearnedUse Use, double Progress)
{
    public static ThemeStanding Of(SegmentKind kind, AdoptedModel? inUse, IReadOnlyList<SegmentKind> everAnsweredFor, LearningFigures? tried)
    {
        ArgumentNullException.ThrowIfNull(everAnsweredFor);

        return new ThemeStanding(UseOf(kind, inUse, everAnsweredFor), (tried ?? LearningFigures.None).Of(kind)?.Progress ?? 0);
    }

    private static LearnedUse UseOf(SegmentKind kind, AdoptedModel? inUse, IReadOnlyList<SegmentKind> everAnsweredFor)
    {
        if (inUse is not null && inUse.Kinds.Contains(kind))
        {
            return LearnedUse.InUse;
        }

        return everAnsweredFor.Contains(kind) ? LearnedUse.Paused : LearnedUse.Preparing;
    }
}

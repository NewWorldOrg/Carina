namespace Carina.Domain.Segments;

public sealed record ThemeFigures(int Right, int Series, double RightShare)
{
    public const int RightNeeded = 10;

    public const int SeriesNeeded = 3;

    public const double RightShareNeeded = 0.9;

    public bool AreEnough => Right >= RightNeeded && Series >= SeriesNeeded && RightShare >= RightShareNeeded;

    public double Progress
        => new[] { 1, (double)Right / RightNeeded, (double)Series / SeriesNeeded, RightShare / RightShareNeeded }.Min();
}

public sealed record LearningFigures(ThemeFigures? Opening, ThemeFigures? Ending)
{
    public static LearningFigures None { get; } = new(null, null);

    public IReadOnlyList<SegmentKind> Enough => [.. LearnedThemes.Kinds.Where(kind => Of(kind) is { AreEnough: true })];

    public ThemeFigures? Of(SegmentKind kind) => kind switch
    {
        SegmentKind.Opening => Opening,
        SegmentKind.Ending => Ending,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only the opening and the ending are learned."),
    };
}

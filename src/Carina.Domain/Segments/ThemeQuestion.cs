namespace Carina.Domain.Segments;

public sealed record ThemeQuestion(SeriesMember Recording, SegmentKind Kind, IReadOnlyList<ThemeCandidate> Candidates)
{
    public ThemePlace? Decided { get; init; }

    public bool IsDecidedByOtherEpisodes { get; init; }

    public bool IsDecidedByCaptions { get; init; }

    public IReadOnlyList<ThemeExample> Viewed { get; init; } = [];
}

namespace Carina.Domain.Segments;

public sealed record ThemeCandidate(ThemePlace Place, IReadOnlyList<double> Clues);

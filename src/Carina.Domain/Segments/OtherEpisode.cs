namespace Carina.Domain.Segments;

public sealed record OtherEpisode(ReadOnlyMemory<PlacedFrame> Frames, ReadOnlyMemory<uint> Fingerprints, IReadOnlyList<LearningDataGap> Gaps, ProgrammeSpan Programme);

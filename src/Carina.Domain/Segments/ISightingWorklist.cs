using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed record AwaitedSighting(Recording Recording, LearningExtraction Record, DateTime DetectedAt);

public interface ISightingWorklist
{
    Task<IReadOnlyList<AwaitedSighting>> AwaitingAsync(
        int readerVersion,
        IReadOnlyCollection<RecordingId> passedOver,
        IReadOnlyCollection<RecordingId> triedAgain,
        int skip,
        int atMost,
        CancellationToken cancellationToken);
}

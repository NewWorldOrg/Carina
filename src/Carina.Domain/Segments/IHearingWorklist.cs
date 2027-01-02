using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed record AwaitedHearing(Recording Recording, LearningExtraction Record, DateTime DetectedAt);

public interface IHearingWorklist
{
    Task<IReadOnlyList<AwaitedHearing>> AwaitingAsync(
        SpeechModelInUse inUse,
        IReadOnlyCollection<RecordingId> passedOver,
        IReadOnlyCollection<RecordingId> triedAgain,
        int skip,
        int atMost,
        CancellationToken cancellationToken);
}

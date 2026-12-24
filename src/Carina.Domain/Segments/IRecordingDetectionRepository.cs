using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public interface IRecordingDetectionRepository
{
    Task<RecordingDetection?> FindAsync(RecordingId recording, CancellationToken cancellationToken);

    Task<SkippableRecordings> CountSkippableAsync(double threshold, CancellationToken cancellationToken);

    Task KeepAsync(RecordingDetection detection, CancellationToken cancellationToken);
}

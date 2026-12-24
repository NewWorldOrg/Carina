using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeChapterChoices(IRecordingDetectionRepository detections)
{
    public async Task<EncodeChapterChoice> ReadAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return EncodeChapterChoice.Of(SegmentStanding.Of(await detections.FindAsync(recording, cancellationToken)));
    }
}

using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public interface ISponsorSightingRepository
{
    Task<IReadOnlyList<SponsorSighting>> ListAsync(RecordingId recording, CancellationToken cancellationToken);

    Task<RecordingSighting?> FindFinishedAsync(RecordingId recording, CancellationToken cancellationToken);

    Task KeepAsync(SponsorSighting sighting, CancellationToken cancellationToken);

    Task FinishAsync(RecordingSighting sighting, CancellationToken cancellationToken);
}

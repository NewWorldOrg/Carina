using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldSponsorSightings : ISponsorSightingRepository
{
    private readonly Lock gate = new();

    private readonly List<SponsorSighting> sightings = [];

    private readonly Dictionary<RecordingId, RecordingSighting> finished = [];

    public IReadOnlyList<SponsorSighting> All()
    {
        lock (gate)
        {
            return [.. sightings];
        }
    }

    public RecordingSighting? FinishedOf(RecordingId recording)
    {
        lock (gate)
        {
            return finished.GetValueOrDefault(recording);
        }
    }

    public Task<IReadOnlyList<SponsorSighting>> ListAsync(RecordingId recording, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<SponsorSighting>>([.. All().Where(seen => seen.RecordingId.Equals(recording))]);

    public Task<RecordingSighting?> FindFinishedAsync(RecordingId recording, CancellationToken cancellationToken) => Task.FromResult(FinishedOf(recording));

    public Task KeepAsync(SponsorSighting sighting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sighting);

        lock (gate)
        {
            sightings.Add(sighting);
        }

        return Task.CompletedTask;
    }

    public Task FinishAsync(RecordingSighting sighting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sighting);

        lock (gate)
        {
            finished[sighting.RecordingId] = sighting;
        }

        return Task.CompletedTask;
    }
}

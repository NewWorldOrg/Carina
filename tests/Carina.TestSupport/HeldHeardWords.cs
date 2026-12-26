using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldHeardWords : IHeardWordsRepository
{
    private readonly Lock gate = new();

    private readonly List<HeardWords> words = [];

    private readonly Dictionary<RecordingId, RecordingHearing> hearings = [];

    public IReadOnlyList<HeardWords> All()
    {
        lock (gate)
        {
            return [.. words];
        }
    }

    public RecordingHearing? HearingOf(RecordingId recording)
    {
        lock (gate)
        {
            return hearings.GetValueOrDefault(recording);
        }
    }

    public Task<IReadOnlyList<HeardWords>> ListAsync(RecordingId recording, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<HeardWords>>([.. All().Where(heard => heard.RecordingId.Equals(recording))]);

    public Task<RecordingHearing?> FindHearingAsync(RecordingId recording, CancellationToken cancellationToken) => Task.FromResult(HearingOf(recording));

    public Task KeepAsync(HeardWords heard, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heard);

        lock (gate)
        {
            words.Add(heard);
        }

        return Task.CompletedTask;
    }

    public Task FinishAsync(RecordingHearing hearing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hearing);

        lock (gate)
        {
            hearings[hearing.RecordingId] = hearing;
        }

        return Task.CompletedTask;
    }
}

using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public interface IHeardWordsRepository
{
    Task<IReadOnlyList<HeardWords>> ListAsync(RecordingId recording, CancellationToken cancellationToken);

    Task<RecordingHearing?> FindHearingAsync(RecordingId recording, CancellationToken cancellationToken);

    Task KeepAsync(HeardWords words, CancellationToken cancellationToken);

    Task FinishAsync(RecordingHearing hearing, CancellationToken cancellationToken);
}

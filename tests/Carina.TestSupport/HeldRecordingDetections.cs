using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldRecordingDetections : IRecordingDetectionRepository
{
    private readonly Lock gate = new();

    private readonly Dictionary<RecordingId, RecordingDetection> held = [];

    private readonly List<double> countedAt = [];

    public int Keeps { get; private set; }

    public SkippableRecordings Skippable { get; set; } = SkippableRecordings.None;

    public IReadOnlyList<double> CountedAt
    {
        get
        {
            lock (gate)
            {
                return [.. countedAt];
            }
        }
    }

    public IReadOnlyList<RecordingDetection> All()
    {
        lock (gate)
        {
            return [.. held.Values];
        }
    }

    public RecordingDetection? Of(RecordingId recording)
    {
        lock (gate)
        {
            return held.GetValueOrDefault(recording);
        }
    }

    public Task<RecordingDetection?> FindAsync(RecordingId recording, CancellationToken cancellationToken) => Task.FromResult(Of(recording));

    public Task<SkippableRecordings> CountSkippableAsync(double threshold, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            countedAt.Add(threshold);
        }

        return Task.FromResult(Skippable);
    }

    public Task KeepAsync(RecordingDetection detection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(detection);

        lock (gate)
        {
            held[detection.RecordingId] = detection;
            Keeps++;
        }

        return Task.CompletedTask;
    }
}

using System.Collections.Concurrent;

using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

internal sealed class HeldSightingWorklist(HeldLearningExtractions records, HeldRecordingDetections detections, HeldSponsorSightings sightings, List<Recording> recordings) : ISightingWorklist
{
    public Task<IReadOnlyList<AwaitedSighting>> AwaitingAsync(
        int readerVersion,
        IReadOnlyCollection<RecordingId> passedOver,
        IReadOnlyCollection<RecordingId> triedAgain,
        int skip,
        int atMost,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<AwaitedSighting>>(
        [
            .. recordings
                .Where(recording => !passedOver.Contains(recording.Id)
                                    && RecordingSighting.IsAwaited(detections.Of(recording.Id), sightings.FinishedOf(recording.Id), readerVersion, triedAgain.Contains(recording.Id)))
                .OrderByDescending(recording => recording.StartedAtActual)
                .Skip(skip)
                .Take(atMost)
                .Select(recording => new AwaitedSighting(recording, records.Row(recording.Id)!, detections.Of(recording.Id)!.DetectedAt)),
        ]);
}

internal sealed class HeldLettersReader : ISponsorLettersReader
{
    public ConcurrentQueue<PicturesToRead> Asked { get; } = new();

    public int Stopped { get; private set; }

    public Func<PicturesToRead, CancellationToken, Task<SponsorLettersRead>> Answer { get; set; } = (_, _) => Task.FromResult(SponsorLettersRead.Read(true));

    public async Task<SponsorLettersRead> ReadAsync(PicturesToRead asked, CancellationToken cancellationToken)
    {
        Asked.Enqueue(asked);

        try
        {
            return await Answer(asked, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Stopped++;

            throw;
        }
    }
}

internal sealed class SponsorLettersHarness : IDisposable
{
    public static readonly double[] ABreak = [100, 115, 130];

    private readonly WordsHearingHarness made = new();

    public SegmentDetectionHarness Detection => made.Detection;

    public WordsHearingHarness Made => made;

    public HeldLettersReader Reader { get; } = new();

    public KeptLines<SponsorLettersJob> Log { get; } = new();

    public SponsorLettersSettings Settings { get; init; } = new()
    {
        BeforeFirstLook = TimeSpan.Zero,
        BetweenLooks = TimeSpan.FromMilliseconds(5),
        AfterARecording = TimeSpan.FromMilliseconds(5),
        WhileReading = TimeSpan.FromMilliseconds(5),
    };

    public IReadOnlyList<(double From, double Until)> Read
        => [.. Reader.Asked.Select(asked => (Math.Round(asked.From.TotalSeconds, 1), Math.Round(asked.Until.TotalSeconds, 1)))];

    public SponsorLettersJob Job()
        => new(
            Detection.Scopes,
            Reader,
            Detection.Lowest,
            new OutputRootMounts(made.Mounts),
            new BoundedDiskReads(TimeProvider.System),
            Settings,
            new FixedClock(WordsHearingHarness.HeardAt),
            Log);

    public Task<RecordingId> DetectedAsync(int daysAgo, bool withAFile = true, OutputRoot? under = null) => made.DetectedAsync(daysAgo, withAFile, ABreak, under);

    public Task<RecordingDetection?> DetectAsync(int minutesLater) => made.DetectAsync(minutesLater);

    public void Dispose() => made.Dispose();
}

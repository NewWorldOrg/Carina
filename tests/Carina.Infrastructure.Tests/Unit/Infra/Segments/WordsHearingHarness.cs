using System.Collections.Concurrent;

using Carina.Domain.Base;
using Carina.Domain.Integrity;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

internal sealed class HeldHearingWorklist(HeldLearningExtractions records, HeldRecordingDetections detections, HeldHeardWords words) : IHearingWorklist
{
    public List<Recording> Recordings { get; } = [];

    public int Asked { get; private set; }

    public Task<IReadOnlyList<AwaitedHearing>> AwaitingAsync(
        SpeechModelInUse inUse,
        IReadOnlyCollection<RecordingId> passedOver,
        IReadOnlyCollection<RecordingId> triedAgain,
        int skip,
        int atMost,
        CancellationToken cancellationToken)
    {
        Asked++;

        return Task.FromResult<IReadOnlyList<AwaitedHearing>>(
        [
            .. Recordings
                .Where(recording => !passedOver.Contains(recording.Id)
                                    && RecordingHearing.IsAwaited(detections.Of(recording.Id), words.HearingOf(recording.Id), inUse, triedAgain.Contains(recording.Id)))
                .OrderByDescending(recording => recording.StartedAtActual)
                .Skip(skip)
                .Take(atMost)
                .Select(recording => new AwaitedHearing(recording, records.Row(recording.Id)!, detections.Of(recording.Id)!.DetectedAt)),
        ]);
    }
}

internal sealed class HeldListener : IWordsListener
{
    public ConcurrentQueue<WordsToHear> Asked { get; } = new();

    public ConcurrentQueue<SpeechModel> With { get; } = new();

    public int Stopped { get; private set; }

    public Func<WordsToHear, CancellationToken, Task<WordsListened>> Answer { get; set; } = (_, _) => Task.FromResult(WordsListened.Heard("架空の声"));

    public bool IsReady { get; set; } = true;

    public async Task<WordsListened> ListenAsync(SpeechModel model, WordsToHear asked, CancellationToken cancellationToken)
    {
        Asked.Enqueue(asked);
        With.Enqueue(model);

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

internal sealed class WordsHearingHarness : IDisposable
{
    public static readonly double[] ABreak = [100, 130, 160];

    public static readonly DateTime HeardAt = SegmentDetectionHarness.Now.AddMinutes(1);

    public static readonly OutputRoot Unmounted = new("elsewhere");

    private static readonly OutputRoot Root = new("primary");

    private readonly TempTree tree = new();

    public SegmentDetectionHarness Detection { get; } = new();

    public HeldListener Listener { get; } = new();

    public HeldSpeechModelStandings Standings { get; } = new();

    public SpeechModels Models { get; init; } = MadeUpSpeechModels.Both();

    public KeptLines<WordsHearingJob> Log { get; } = new();

    public WordsHearingSettings Settings { get; init; } = new()
    {
        BeforeFirstLook = TimeSpan.Zero,
        BetweenLooks = TimeSpan.FromMilliseconds(5),
        AfterARecording = TimeSpan.FromMilliseconds(5),
        WhileHearing = TimeSpan.FromMilliseconds(5),
    };

    public IntegritySettings Mounts => new() { OutputRoots = [new StorageRootPath(Root, tree.Root)] };

    public IReadOnlyList<(double From, double Until)> Heard
        => [.. Listener.Asked.Select(asked => (Math.Round(asked.From.TotalSeconds, 1), Math.Round(asked.Until.TotalSeconds, 1)))];

    public WordsHearingJob Job(TimeProvider? clock = null)
        => new(
            Detection.Scopes,
            Listener,
            Models,
            Standings,
            Detection.Lowest,
            new OutputRootMounts(Mounts),
            new BoundedDiskReads(TimeProvider.System),
            Settings,
            clock ?? new FixedClock(HeardAt),
            Log);

    public async Task<RecordingId> DetectedAsync(int daysAgo, bool withAFile = true, double[]? cuts = null, OutputRoot? under = null)
    {
        RecordingId id = await Detection.ReadAsync(daysAgo, "架空の物語", cuts: cuts ?? ABreak);
        ProgrammeCopy copy = Detection.Records.Row(id)!.Programme;
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(copy.NetworkId, copy.ServiceId, new EventId(700 + daysAgo), copy.ProgrammeStartsAt),
            under ?? Root,
            RecordingFileName.For(id, ".m2ts"),
            copy.RecordingStartedAt,
            copy.RecordingStartedAt.AddHours(1),
            new ProgrammeSnapshot(copy.Name, string.Empty, string.Empty, [], copy.RecordingStartedAt, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            copy.RecordingStartedAt);

        Detection.Hearings.Recordings.Add(recording);

        if (withAFile)
        {
            tree.Holding(recording.FileName.Value, 188);
        }

        await DetectAsync();

        return id;
    }

    public async Task<RecordingDetection?> DetectAsync(int minutesLater = 0)
        => (await Detection.Job(at: SegmentDetectionHarness.Now.AddMinutes(minutesLater)).LookAsync(CancellationToken.None)).Detected;

    public void Dispose()
    {
        Detection.Dispose();
        tree.Dispose();
    }
}

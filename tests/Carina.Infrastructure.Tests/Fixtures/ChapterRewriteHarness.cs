using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;

namespace Carina.Infrastructure.Tests.Fixtures.Encodings;

internal sealed class ChapterRewriteHarness : IDisposable
{
    public static readonly TimeSpan HeadSkip = TimeSpan.FromSeconds(0.5);

    public ChapterRewriteHarness(EncodeHarness? encodes = null)
    {
        Encodes = encodes ?? new EncodeHarness();
        Openings = new ArtefactOpenings(Encodes.Clock);
        Lately = new TroublesToldLately(Encodes.Clock);
    }

    public EncodeHarness Encodes { get; }

    public HeldChapterRewriteWorklist Worklist { get; } = new();

    public HeldStanding Standing { get; } = new();

    public ArtefactOpenings Openings { get; }

    public HeldFreeSpace Room { get; } = new();

    public TroublesToldLately Lately { get; }

    public HeardOf<ArtefactChapterRewrites> Log { get; } = new();

    public ChapterRewriteMux Mux => new(Encodes.ScratchFiles, Encodes.Programmes, Encodes.Clock);

    public ArtefactChapterRewrites Rewrites => new(
        Worklist,
        Standing,
        Encodes.Jobs,
        Encodes.Chapters,
        Mux,
        Encodes.Places,
        Encodes.Placer,
        Encodes.Cleaner,
        new ArtefactRewriteDomainService(Openings, Encodes.Clock),
        Room,
        Lately,
        Encodes.Clock,
        Log);

    public DateTime Now => Encodes.Clock.GetUtcNow().UtcDateTime;

    public DateTime? DetectedAt { get; set; }

    public EncodeJob Stood(TimeSpan recorded, IReadOnlyList<ChapterSegment> carried, byte[] artefact)
    {
        RecordingId recording = RecordingId.New();
        EncodeProfileId profile = EncodeProfileId.New();
        EncodeJob job = EncodeJob.Rehydrate(
            EncodeJobId.New(),
            recording,
            profile,
            EncodeDestinationId.New(),
            EncodeHarness.Encodes,
            EncodeJobStatus.Completed,
            EncodeJob.FirstAttempt,
            EncodeHarness.Queued,
            EncodeHarness.Started,
            EncodeHarness.Started.AddMinutes(10),
            null,
            EncodeFileName.Artefact(recording, profile),
            null,
            null,
            null,
            new EncodeTimeline(TimeSpan.FromSeconds(3.2), HeadSkip, recorded, recorded - HeadSkip),
            new ChapterReading(ChapterDetectorName.Ffmpeg, carried.Count is 0 ? ChapterVerdict.NothingFound : ChapterVerdict.Marked, 0.1, EncodeHarness.Started));
        Encodes.Jobs.Jobs.Add(job);
        Encodes.Chapters.RecordAsync(job.Id, EncodeChapter.Mark(job.Id, carried), CancellationToken.None).GetAwaiter().GetResult();
        File.WriteAllBytes(Encodes.ArtefactPathOf(job), artefact);

        return job;
    }

    public RecordingDetection Awaiting(EncodeJob job, SegmentDetectionState state, DateTime? lastRewrittenAt, params SegmentSpan[] stretches)
        => Awaiting(job, SegmentModelVersion.FirstNumber, state, lastRewrittenAt, stretches);

    public RecordingDetection Awaiting(
        EncodeJob job,
        int modelVersion,
        SegmentDetectionState state,
        DateTime? lastRewrittenAt,
        params SegmentSpan[] stretches)
    {
        double breaks = stretches.Where(stretch => stretch.Kind is SegmentKind.Break).Sum(stretch => stretch.Length.Ticks);
        RecordingDetection detection = RecordingDetection.Rehydrate(
            job.RecordingId,
            modelVersion,
            state,
            stretches,
            breaks / stretches[^1].Ends.Ticks,
            [],
            2,
            DetectedAt ?? Now,
            DetectedAt ?? Now);
        Worklist.Subjects.Add(new ChapterRewriteSubject(job, detection, lastRewrittenAt));

        return detection;
    }

    public void Dispose() => Encodes.Dispose();
}

internal sealed class HeldChapterRewriteWorklist : IChapterRewriteWorklist
{
    public List<ChapterRewriteSubject> Subjects { get; } = [];

    public List<(DateTime RewrittenSince, IReadOnlyCollection<EncodeJobId> PassedOver, int AtMost)> Asked { get; } = [];

    public Task<IReadOnlyList<ChapterRewriteSubject>> AwaitingAsync(
        DateTime rewrittenSince,
        IReadOnlyCollection<EncodeJobId> passedOver,
        int atMost,
        CancellationToken cancellationToken)
    {
        Asked.Add((rewrittenSince, passedOver, atMost));

        return Task.FromResult<IReadOnlyList<ChapterRewriteSubject>>([.. Subjects.Where(subject => !passedOver.Contains(subject.Job.Id)).Take(atMost)]);
    }
}

internal sealed class HeldStanding : ICaptionTrackWorklist
{
    public bool WithNothingInHand { get; set; } = true;

    public Task<IReadOnlyList<CaptionTrackSubject>> AwaitingAsync(int atMost, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<CaptionTrackSubject>>([]);

    public Task<bool> StandsWithNothingInHandAsync(EncodeJob job, CancellationToken cancellationToken)
        => Task.FromResult(WithNothingInHand && job.StandsAsTheArtefact);
}

internal sealed class HeldFreeSpace : IFreeSpaceReader
{
    public long? Free { get; set; } = long.MaxValue;

    public long? FreeBytes(string directory) => Free;
}

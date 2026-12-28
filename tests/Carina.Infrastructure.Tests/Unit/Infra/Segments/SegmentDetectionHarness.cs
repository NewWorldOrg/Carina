using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

internal sealed class HeldDetectionWorklist(HeldLearningExtractions records, HeldLearningData data, HeldRecordingDetections detections, HeldHeardWords words, HeldSponsorSightings sightings) : IDetectionWorklist
{
    public HashSet<RecordingId> Kept { get; } = [];

    public HashSet<RecordingId> Unreadable { get; } = [];

    public int Asked { get; private set; }

    public List<RecordingId> Read { get; } = [];

    public List<RecordingId> ComparedWith { get; } = [];

    public List<DateTime?> CaptionLinesRead { get; } = [];

    public Action? OnceRead { get; set; }

    public Task<LearningExtraction?> NextAsync(int versionInUse, IReadOnlyCollection<RecordingId> passedOver, CancellationToken cancellationToken)
    {
        Asked++;

        return Task.FromResult(records.All()
            .Where(record => Kept.Contains(record.RecordingId)
                             && !passedOver.Contains(record.RecordingId)
                             && RecordingDetection.IsAwaited(record, detections.Of(record.RecordingId), versionInUse, words.HearingOf(record.RecordingId), sightings.FinishedOf(record.RecordingId), CaptionLinesAt(record.RecordingId)))
            .OrderByDescending(record => record.Programme.RecordingStartedAt)
            .ThenBy(record => record.RecordingId.Value)
            .FirstOrDefault());
    }

    public Task<IReadOnlyList<LearningExtraction>> RecordsAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<LearningExtraction>>(
        [
            .. records.All()
                .Where(record => record.State is LearningExtractionState.Done or LearningExtractionState.Partial && recordings.Contains(record.RecordingId))
                .OrderBy(record => record.Programme.RecordingStartedAt)
                .ThenBy(record => record.RecordingId.Value),
        ]);

    public Task<IReadOnlyList<LearningDataPart>> PartsAsync(RecordingId recording, IReadOnlyCollection<LearningDataKind> kinds, CancellationToken cancellationToken)
    {
        if (Unreadable.Contains(recording))
        {
            throw new InvalidDataException("The learning data of this recording cannot be read.");
        }

        (kinds.Contains(LearningDataKind.Loudness) ? Read : ComparedWith).Add(recording);

        IReadOnlyList<LearningDataPart> parts =
        [
            .. data.Of(recording)
                .Where(block => kinds.Contains(block.Kind))
                .OrderBy(block => block.Kind)
                .ThenBy(block => block.Chunk)
                .Select(Part)
                .OfType<LearningDataPart>(),
        ];

        if (kinds.Contains(LearningDataKind.CaptionLines))
        {
            CaptionLinesRead.Add(CaptionLinesAt(recording));
        }

        OnceRead?.Invoke();

        return Task.FromResult(parts);
    }

    private DateTime? CaptionLinesAt(RecordingId recording) => data.Of(recording).FirstOrDefault(block => block is { Kind: LearningDataKind.CaptionLines, Chunk: 0 })?.WrittenAt;

    private static LearningDataPart? Part(LearningDataBlock block) => block.TryRead(out LearningDataPart? part) ? part : null;
}

internal sealed class SegmentDetectionHarness : IDisposable
{
    public const int Seconds = 300;

    public const int FramesASecond = 10;

    public const byte Loud = 40;

    public static readonly DateTime Now = new(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc);

    public static readonly double[] AnOpening = [60, 130];

    private readonly ServiceProvider provider;

    private readonly List<string> films = [];

    private readonly TimeProvider? clock;

    public SegmentDetectionHarness(TimeProvider? clock = null)
    {
        this.clock = clock;
        Worklist = new HeldDetectionWorklist(Records, Data, Detections, Words, Sightings);
        Hearings = new HeldHearingWorklist(Records, Detections, Words);
        AwaitedSightings = new HeldSightingWorklist(Records, Detections, Sightings, Hearings.Recordings);
        Busyness = new HeldBusyness(() => new Busyness(Recording, Watching, NextReservationStartsAt));
        HeldArchive archive = new(Guide);
        provider = new ServiceCollection()
            .AddSingleton<ILearningExtractionRepository>(Records)
            .AddSingleton<ILearningDataRepository>(Data)
            .AddScoped<IAtomicWrite, UnguardedWrites>()
            .AddSingleton<IBusynessReader>(Busyness)
            .AddScoped<IOccupancyReader, OccupancyReader>()
            .AddSingleton<IDetectionWorklist>(Worklist)
            .AddSingleton<ICatalogWorklist>(new HeldCatalogWorklist(Records, Data))
            .AddSingleton<ICatalogRepository>(Catalog)
            .AddSingleton<ISegmentModelVersionRepository>(Versions)
            .AddSingleton<IRecordingDetectionRepository>(Detections)
            .AddSingleton<IHeardWordsRepository>(Words)
            .AddSingleton<IHearingWorklist>(Hearings)
            .AddSingleton<ISponsorSightingRepository>(Sightings)
            .AddSingleton<ISightingWorklist>(AwaitedSightings)
            .AddSingleton<IProgrammeRepository>(Guide)
            .AddSingleton<IArchivedProgrammeRepository>(archive)
            .AddSingleton<IGuideNames>(new HeldGuideNames(Guide, archive))
            .AddSingleton(Lowest)
            .AddSingleton(SegmentDetectionSettings.Default)
            .AddScoped<NextProgrammeDomainService>()
            .AddScoped<SegmentContextDomainService>()
            .AddScoped<SegmentDetecting>()
            .BuildServiceProvider();

        Store = new LearningRecords(provider.GetRequiredService<IServiceScopeFactory>(), clock ?? new FixedClock(Now));
    }

    public HeldLearningExtractions Records { get; } = new();

    public HeldLearningData Data { get; } = new();

    public HeldBusyness Busyness { get; }

    public HeldDetectionWorklist Worklist { get; }

    public HeldCatalog Catalog { get; } = new();

    public HeldSegmentModelVersions Versions { get; } = new();

    public HeldRecordingDetections Detections { get; } = new();

    public HeldHeardWords Words { get; } = new();

    public HeldHearingWorklist Hearings { get; }

    public HeldSponsorSightings Sightings { get; } = new();

    public HeldSightingWorklist AwaitedSightings { get; }

    public HeldProgrammes Guide { get; } = new();

    public LearningRecords Store { get; }

    public LowestPriorityScheduler Lowest { get; } = new();

    public MatchedAtOnce MatchedAtOnce { get; } = new();

    public KeptLines<SegmentDetectionJob> Log { get; } = new();

    public bool Recording { get; set; }

    public bool Watching { get; set; }

    public DateTime? NextReservationStartsAt { get; set; }

    public IServiceScopeFactory Scopes => provider.GetRequiredService<IServiceScopeFactory>();

    public static ProgrammeCopy Copy(string series, DateTime startedAt, int station = 1) => Copy(series, startedAt, station, []);

    public SegmentDetectionJob Job(SegmentDetectionSettings? settings = null, DateTime? at = null)
        => new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Store,
            MatchedAtOnce,
            settings ?? SegmentDetectionSettings.Default,
            at is null && clock is not null ? clock : new FixedClock(at ?? Now),
            Log);

    public SegmentDetecting Detecting() => provider.CreateScope().ServiceProvider.GetRequiredService<SegmentDetecting>();

    public async Task<RecordingId> ReadAsync(
        int daysAgo,
        string series,
        int station = 1,
        double[]? cuts = null,
        bool matched = true,
        LearningDataGap? gap = null,
        bool anime = false,
        double[]? theme = null)
    {
        RecordingId id = RecordingId.New();
        DateTime started = Now.AddDays(-daysAgo).AddMinutes(-20);
        LearningExtraction record = LearningExtraction.Waiting(id, Copy(series, started, station, anime ? [new ProgrammeGenre(7, 0)] : []), started);

        record.Read(ExtractionVersion.Current, started);
        record.ReadOn(null, gap is null ? [] : [gap], TimeSpan.Zero, started);
        record.Reached(TimeSpan.FromSeconds(Seconds), started.AddSeconds(Seconds));
        record.Finish(Now.AddMinutes(-10));

        if (matched)
        {
            record.Matched(Now.AddMinutes(-10));
        }

        Records.Hold(record);
        Worklist.Kept.Add(id);

        LearningDataChunk chunk = LearningDataChunk.Of(
            0,
            FrameClock.Of(FramesASecond, 1, TimeSpan.Zero),
            [],
            Loudness(cuts ?? []),
            [],
            Frames(cuts ?? [], theme ?? cuts ?? [], Film(series), Film(id.Wire)),
            []);

        foreach (LearningDataKind kind in new[] { LearningDataKind.Loudness, LearningDataKind.FrameLights })
        {
            await Data.KeepAsync(LearningDataBlock.Of(id, LearningDataPart.Of(chunk, kind), ExtractionVersion.Current, started), CancellationToken.None);
        }

        return id;
    }

    public void ReadAgain(RecordingId id, int minutesLater = 1)
    {
        DateTime at = Now.AddMinutes(minutesLater);
        LearningExtraction record = Records.Row(id)!;
        ExtractionVersion newer = new(LearningData.ExtractionVersion + 1, ExtractionOrigin.RecordingFile);

        record.Outdate(newer, at);
        record.Read(newer, at);
        record.Reached(TimeSpan.FromSeconds(Seconds), at);
        record.Finish(at);
        record.Matched(at);
        Records.Hold(record);
    }

    public void KnowTheOpening(double from, double to, params RecordingId[] heardIn)
    {
        CatalogEntryId id = CatalogEntryId.New();

        Catalog.Entries.Add(CatalogEntry.Rehydrate(
            id,
            CatalogKind.Opening,
            0.8,
            CatalogDecision.Pattern,
            TimeSpan.FromSeconds(to - from),
            new byte[sizeof(uint) * 4],
            Math.Max(2, heardIn.Length),
            1,
            1,
            Now,
            Now,
            Now,
            CatalogKinds.Version));
        Catalog.Occurrences.AddRange(heardIn.Select(recording => CatalogOccurrence.Found(
            id,
            recording,
            new SoundSpan(TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to)),
            Records.Row(recording)!.Programme,
            0.05,
            Now)));
    }

    public void Dispose()
    {
        provider.Dispose();
        Lowest.Dispose();
    }

    private static ProgrammeCopy Copy(string series, DateTime startedAt, int station, IReadOnlyList<ProgrammeGenre> genres)
    {
        int episode = (startedAt - DateTime.UnixEpoch).Days;

        return new ProgrammeCopy(
            new NetworkId(station),
            new ServiceId(station),
            startedAt,
            startedAt.AddSeconds(Seconds),
            startedAt,
            $"{series} #{episode}",
            genres,
            [],
            episode,
            AudioMode.Stereo,
            series);
    }

    private static byte[] Loudness(double[] cuts)
    {
        int perSecond = SoundReader.SampleRate / SoundLoudness.Hop;
        byte[] loudness = [.. Enumerable.Repeat(Loud, Seconds * perSecond)];

        foreach (double cut in cuts)
        {
            int middle = (int)Math.Round(cut * perSecond);

            loudness.AsSpan(middle - (perSecond / 4), perSecond / 2).Fill(SoundLoudness.Silent);
        }

        return loudness;
    }

    private int Film(string name)
    {
        if (!films.Contains(name))
        {
            films.Add(name);
        }

        return films.IndexOf(name);
    }

    private static FrameLight[] Frames(double[] cuts, double[] theme, int ofTheTheme, int ofItsOwn)
    {
        FrameLight[] frames = [.. Enumerable.Range(0, Seconds * FramesASecond).Select(frame => new FrameLight(BrightnessAt((double)frame / FramesASecond), 2))];

        foreach (double cut in cuts)
        {
            int middle = (int)Math.Round(cut * FramesASecond);

            frames.AsSpan(middle - 2, 4).Fill(new FrameLight(0, 2));
        }

        return frames;

        byte BrightnessAt(double second)
            => theme is [double from, double to] && second >= from && second < to
                ? SyntheticFilm.BrightnessAt(second - from, ofTheTheme)
                : SyntheticFilm.BrightnessAt(second, ofItsOwn);
    }

    private sealed class FixedClock(DateTime at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(at);
    }
}

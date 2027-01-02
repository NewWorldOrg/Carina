using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Integrity;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Unit.Infra.Segments;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Trait("Category", "DbIntegration")]
public sealed class HearingCounterTests : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Started = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly OutputRoot Root = new("primary");

    private static readonly OutputRoot Spare = new("spare");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree tree = new();

    private readonly HashSet<RecordingId> unread = [];

    private readonly ServiceProvider container;

    private BoundedDiskReads reads = new(TimeProvider.System);

    private int recorded;

    public HearingCounterTests(MigratedRepositoryDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        container = database.Infrastructure(services =>
        {
            services.AddSingleton(new IntegritySettings { OutputRoots = [new StorageRootPath(Root, tree.Under(Root.Value)), new StorageRootPath(Spare, tree.Under(Spare.Value))] });
            services.AddSingleton(_ => reads);
            services.AddSingleton<IBusynessReader>(new HeldBusyness(() => new Busyness(false, false, null)));
            services.AddSingleton<IWordsListener>(new HeldListener());
            services.AddSingleton(MadeUpSpeechModels.Both());
            services.AddSingleton<ISpeechModelStandings>(new HeldSpeechModelStandings());
            RegisteredServices.Wrap<IDetectionWorklist>(services, held => new WorklistThatRefuses(held, unread));
        });
    }

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await context.Set<RecordingHearing>().ExecuteDeleteAsync(Cancel);
        await context.Set<LearningExtraction>().ExecuteDeleteAsync(Cancel);
        await context.Set<Recording>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync()
    {
        await container.DisposeAsync();
        tree.Dispose();
    }

    [Fact(DisplayName = "BR-CD-032: the recordings heard to their end with a model by the rules in use are counted among those detected by them whose file is there, whatever failed and whenever they were detected")]
    public async Task TheRecordingsHeardAreCountedAmongThoseThatCanBe()
    {
        Assert.Equal(HearingCounts.None, await CountAsync(MadeUpSpeechModels.First));

        await HeardAsync(await HeldAsync(), MadeUpSpeechModels.First);
        await HeardAsync(await HeldAsync(), MadeUpSpeechModels.First, failed: 2, detectedAt: Started);
        await HeardAsync(await HeldAsync(), MadeUpSpeechModels.Second);
        await HeldAsync(LearningExtractionState.Partial);

        Assert.Equal(new HearingCounts(4, 2), await CountAsync(MadeUpSpeechModels.First));
        Assert.Equal(new HearingCounts(4, 1), await CountAsync(MadeUpSpeechModels.Second));

        await ByEarlierRulesAsync();

        Assert.Equal(new HearingCounts(4, 0), await CountAsync(MadeUpSpeechModels.First));
    }

    [Fact(DisplayName = "BR-CD-032: a recording whose file is gone, one kept under another root, one not detected by the rules in use and one still being read are not counted, heard or not")]
    public async Task WhatCannotBeHeardIsNotCounted()
    {
        await HeardAsync(await HeldAsync(withAFile: false), MadeUpSpeechModels.First);
        await HeardAsync(await HeldAsync(root: new OutputRoot("elsewhere")), MadeUpSpeechModels.First);
        await HeardAsync(await HeldAsync(rulesVersion: SegmentRules.Version - 1), MadeUpSpeechModels.First);
        await HeardAsync(await HeldAsync(rulesVersion: null), MadeUpSpeechModels.First);
        await HeldAsync(LearningExtractionState.Reading);

        Assert.Equal(HearingCounts.None, await CountAsync(MadeUpSpeechModels.First));
    }

    [Fact(DisplayName = "BR-CD-032: a recording the hearing gave up on is not counted")]
    public async Task ARecordingTheHearingGaveUpOnIsNotCounted()
    {
        RecordingId given = await HeldAsync();
        unread.Add(given);
        WordsHearingJob job = container.GetRequiredService<WordsHearingJob>();

        Assert.Equal(new HearingCounts(1, 0), await CountAsync(MadeUpSpeechModels.First));
        await job.LookAsync(Cancel);

        Assert.Equal([given], job.PassedOver);
        Assert.Equal(HearingCounts.None, await CountAsync(MadeUpSpeechModels.First));
    }

    [Fact(DisplayName = "BR-CD-032: the recordings on a disk that does not answer are not counted, and those on the other disks are")]
    public async Task ADiskThatDoesNotAnswerLeavesTheOthersCounted()
    {
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Root);
        reads = silent.Reads;
        await HeardAsync(await HeldAsync(), MadeUpSpeechModels.First);
        await HeldAsync();
        await HeardAsync(await HeldAsync(root: Spare), MadeUpSpeechModels.First);
        await HeldAsync(root: Spare);

        Assert.Equal(new HearingCounts(2, 1), await CountAsync(MadeUpSpeechModels.First));
    }

    private async Task<HearingCounts> CountAsync(SpeechModel model)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IHearingCounter>().CountAsync(model, Cancel);
    }

    private async Task HeardAsync(RecordingId id, SpeechModel model, int failed = 0, DateTime? detectedAt = null)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>().FinishAsync(
            RecordingHearing.Finished(id, detectedAt ?? Started.AddHours(2), model.Name, [], failed, Started.AddHours(3)),
            Cancel);
    }

    private async Task ByEarlierRulesAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.ExecuteSqlAsync($"UPDATE segment_hearing SET rules_version = {SegmentRules.Version - 1}", Cancel);
    }

    private async Task<RecordingId> HeldAsync(
        LearningExtractionState state = LearningExtractionState.Done,
        int? rulesVersion = SegmentRules.Version,
        bool withAFile = true,
        OutputRoot? root = null)
    {
        Recording recording = Recorded(Started.AddDays(recorded++), root ?? Root);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;

        await services.GetRequiredService<IRecordingRepository>().AddAsync(recording, Cancel);
        await services.GetRequiredService<ILearningExtractionRepository>().AddAsync(
            LearningExtraction.Rehydrate(recording.Id, state, ExtractionVersion.Current, HalfAnHour, [], null, null, 0, ProgrammeCopy.Of(recording, null), Started, Started + HalfAnHour, Started.AddHours(1)),
            Cancel);

        if (rulesVersion is { } rules)
        {
            await services.GetRequiredService<IRecordingDetectionRepository>().KeepAsync(Detected(recording.Id, rules), Cancel);
        }

        if (withAFile)
        {
            tree.Holding($"{recording.OutputRoot.Value}/{recording.FileName.Value}", 188);
        }

        return recording.Id;
    }

    private static RecordingDetection Detected(RecordingId id, int rulesVersion)
        => RecordingDetection.Rehydrate(
            id,
            SegmentModelVersion.FirstNumber,
            SegmentDetectionState.NothingFound,
            [new SegmentSpan(TimeSpan.Zero, HalfAnHour, SegmentKind.Programme, 1)],
            0,
            [],
            ExtractionVersion.Current.Number,
            Started,
            Started.AddHours(2),
            rulesVersion);

    private static Recording Recorded(DateTime started, OutputRoot root)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(40_006), new ServiceId(60_006), new EventId(8_600), started),
            root,
            RecordingFileName.For(id, ".m2ts"),
            started,
            started + HalfAnHour,
            new ProgrammeSnapshot("架空の物語", string.Empty, string.Empty, [], started, AudioMode.Stereo, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            started);
        recording.Wrote(HalfAnHour);
        recording.Abort(started + HalfAnHour);
        recording.Settle(RecordingOutcome.Complete, 3_400_000, started + HalfAnHour);

        return recording;
    }

    private sealed class WorklistThatRefuses(IDetectionWorklist held, HashSet<RecordingId> unread) : IDetectionWorklist
    {
        public Task<LearningExtraction?> NextAsync(int versionInUse, IReadOnlyCollection<RecordingId> passedOver, CancellationToken cancellationToken)
            => held.NextAsync(versionInUse, passedOver, cancellationToken);

        public Task<IReadOnlyList<LearningExtraction>> RecordsAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken)
            => held.RecordsAsync(recordings, cancellationToken);

        public Task<IReadOnlyList<LearningDataPart>> PartsAsync(RecordingId recording, IReadOnlyCollection<LearningDataKind> kinds, CancellationToken cancellationToken)
            => unread.Contains(recording) ? throw new InvalidDataException("the learning data cannot be read") : held.PartsAsync(recording, kinds, cancellationToken);
    }
}

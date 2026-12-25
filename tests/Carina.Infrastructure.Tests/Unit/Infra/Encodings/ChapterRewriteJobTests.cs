using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class ChapterRewriteJobTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly TimeSpan Recorded = TimeSpan.FromMinutes(30);

    private readonly ChapterRewriteHarness harness = new();

    private readonly ServiceProvider provider;

    private Busyness busy = new(false, false, null);

    public ChapterRewriteJobTests()
    {
        provider = new ServiceCollection()
            .AddSingleton<IBusynessReader>(new HeldBusyness(() => busy))
            .AddScoped<IOccupancyReader, OccupancyReader>()
            .AddScoped(_ => harness.Rewrites)
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        provider.Dispose();
        harness.Dispose();
    }

    [Fact(DisplayName = "BR-CD-010: while something is recorded or watched no artefact's chapters are written again")]
    public async Task WhileTheMachineIsBusyNothingIsWrittenAgain()
    {
        busy = new Busyness(true, false, null);

        Assert.Equal(SpareTimeVerdict.Recording, (await Job().LookAsync(Cancel)).Verdict);

        busy = new Busyness(false, true, null);

        Assert.Equal(SpareTimeVerdict.Watching, (await Job().LookAsync(Cancel)).Verdict);
        Assert.Empty(harness.Worklist.Asked);
    }

    [Fact(DisplayName = "BR-CD-010: in spare time the artefacts are compared with the detections of their recordings, a few a look, and one that agrees is written down as standing for the detection by its version")]
    public async Task InSpareTimeTheArtefactsAreComparedWithTheDetections()
    {
        EncodeJob agreeing = harness.Stood(Recorded, [], [1, 2, 3]);
        RecordingDetection detection = harness.Awaiting(
            agreeing,
            SegmentModelVersion.FirstNumber + 1,
            SegmentDetectionState.NothingFound,
            null,
            Span(0, Recorded.TotalSeconds, SegmentKind.Programme));

        ChapterRewriteLook look = await Job().LookAsync(Cancel);

        Assert.Equal(SpareTimeVerdict.Spare, look.Verdict);
        Assert.Equal((1, 1), (look.Round!.Read, look.Round.AsCarried));
        Assert.Equal(
            (ChapterDetectorName.Segments, ChapterVerdict.NothingFound, detection.ModelVersion),
            (agreeing.Chapters!.Detector, agreeing.Chapters.Verdict, agreeing.Chapters.ModelVersion));
        Assert.Equal(ChapterRewriteSettings.Default.AtMostALook, harness.Worklist.Asked.Single().AtMost);
    }

    [Fact(DisplayName = "BR-CD-010: an artefact that could not be written again is passed over for a day")]
    public async Task AnArtefactThatFailedIsPassedOverForADay()
    {
        EncodeJob failing = harness.Stood(Recorded, [], [1, 2, 3]);
        harness.Awaiting(failing, SegmentDetectionState.Marked, null, Span(0, 300, SegmentKind.Programme), Span(300, 360, SegmentKind.Break), Span(360, Recorded.TotalSeconds, SegmentKind.Programme));
        harness.Encodes.Standing("exit 1");
        ChapterRewriteJob job = Job();

        Assert.Equal([failing.Id], (await job.LookAsync(Cancel)).Round!.Failed);
        Assert.Equal(0, (await job.LookAsync(Cancel)).Round!.Read);
        Assert.Contains(failing.Id, harness.Worklist.Asked[1].PassedOver);

        ((HandTurnedClock)harness.Encodes.Clock).Turn(ChapterRewrite.OncePer);

        Assert.Equal(1, (await job.LookAsync(Cancel)).Round!.Read);
    }

    [Fact(DisplayName = "a failure is remembered for the day it passes the artefact over and is let go of at the first look after that day")]
    public async Task AFailureIsLetGoOfOnceItsDayHasPassed()
    {
        EncodeJob failing = harness.Stood(Recorded, [], [1, 2, 3]);
        harness.Awaiting(failing, SegmentDetectionState.Marked, null, Span(0, 300, SegmentKind.Programme), Span(300, 360, SegmentKind.Break), Span(360, Recorded.TotalSeconds, SegmentKind.Programme));
        harness.Encodes.Standing("exit 1");
        ChapterRewriteJob job = Job();

        await job.LookAsync(Cancel);
        await job.LookAsync(Cancel);

        Assert.Equal(1, job.FailuresRemembered);

        File.Delete(harness.Encodes.ArtefactPathOf(failing));
        ((HandTurnedClock)harness.Encodes.Clock).Turn(ChapterRewrite.OncePer);

        ChapterRewriteRound later = (await job.LookAsync(Cancel)).Round!;

        Assert.Empty(later.Failed);
        Assert.Empty(harness.Worklist.Asked[^1].PassedOver);
        Assert.Equal(0, job.FailuresRemembered);
    }

    [Fact(DisplayName = "a look that only passed artefacts over sums itself up at debug, and one that failed an artefact sums itself up as information")]
    public async Task ALookThatChangedNothingSumsItselfUpAtDebug()
    {
        EncodeJob missing = harness.Stood(Recorded, [], [1, 2, 3]);
        harness.Awaiting(missing, SegmentDetectionState.Marked, null, Span(0, 300, SegmentKind.Programme), Span(300, 360, SegmentKind.Break), Span(360, Recorded.TotalSeconds, SegmentKind.Programme));
        File.Delete(harness.Encodes.ArtefactPathOf(missing));
        var heard = new HeardOf<ChapterRewriteJob>();
        ChapterRewriteJob job = new(provider.GetRequiredService<IServiceScopeFactory>(), ChapterRewriteSettings.Default, harness.Encodes.Clock, heard);

        await job.LookAsync(Cancel);
        await job.LookAsync(Cancel);

        HeardLine[] passedOver = [.. heard.Saying("A look at the chapters of standing artefacts read")];
        Assert.Equal([LogLevel.Debug, LogLevel.Debug], passedOver.Select(line => line.Level));
        Assert.All(passedOver, line => Assert.Equal(1, line.Value("PassedOver")));

        EncodeJob failing = harness.Stood(Recorded, [], [1, 2, 3]);
        harness.Awaiting(failing, SegmentDetectionState.Marked, null, Span(0, 300, SegmentKind.Programme), Span(300, 360, SegmentKind.Break), Span(360, Recorded.TotalSeconds, SegmentKind.Programme));
        harness.Encodes.Standing("exit 1");

        await job.LookAsync(Cancel);

        HeardLine summed = heard.Saying("A look at the chapters of standing artefacts read")[^1];
        Assert.Equal(LogLevel.Information, summed.Level);
        Assert.Equal(1, summed.Value("Failed"));
    }

    [Fact(DisplayName = "BR-CD-010: a round gives way once the machine is needed")]
    public async Task ARoundGivesWayOnceTheMachineIsNeeded()
    {
        EncodeJob job = harness.Stood(Recorded, [], [1, 2, 3]);
        harness.Awaiting(job, SegmentDetectionState.Marked, null, Span(0, 300, SegmentKind.Programme), Span(300, 360, SegmentKind.Break), Span(360, Recorded.TotalSeconds, SegmentKind.Programme));
        int asked = 0;
        ServiceProvider watched = new ServiceCollection()
            .AddSingleton<IBusynessReader>(new HeldBusyness(() => new Busyness(false, ++asked > 1, null)))
            .AddScoped<IOccupancyReader, OccupancyReader>()
            .AddScoped(_ => harness.Rewrites)
            .BuildServiceProvider();

        await using (watched)
        {
            ChapterRewriteLook look = await new ChapterRewriteJob(
                watched.GetRequiredService<IServiceScopeFactory>(),
                ChapterRewriteSettings.Default,
                harness.Encodes.Clock,
                NullLogger<ChapterRewriteJob>.Instance).LookAsync(Cancel);

            Assert.True(look.Round!.Yielded);
            Assert.Empty(harness.Encodes.Scratch.Files);
        }
    }

    private ChapterRewriteJob Job()
        => new(provider.GetRequiredService<IServiceScopeFactory>(), ChapterRewriteSettings.Default, harness.Encodes.Clock, NullLogger<ChapterRewriteJob>.Instance);

    private static SegmentSpan Span(double starts, double ends, SegmentKind kind)
        => new(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends), kind, 0.9);
}

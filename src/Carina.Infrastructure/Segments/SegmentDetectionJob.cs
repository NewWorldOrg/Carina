using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record SegmentDetectionLook(SpareTimeVerdict? Verdict, RecordingDetection? Detected);

public sealed class SegmentDetectionJob(
    IServiceScopeFactory scopes,
    LearningRecords records,
    MatchedAtOnce matched,
    SegmentDetectionSettings settings,
    TimeProvider clock,
    ILogger<SegmentDetectionJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A detection of segments");

    private readonly Lock gate = new();

    private readonly HashSet<RecordingId> passedOver = [];

    public IReadOnlyCollection<RecordingId> PassedOver
    {
        get
        {
            lock (gate)
            {
                return [.. passedOver];
            }
        }
    }

    public async Task<SegmentDetectionLook> DetectMatchedAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;

        if (await records.FindAsync(id, cancellationToken) is not { } record)
        {
            return new SegmentDetectionLook(null, null);
        }

        SegmentModelVersion version = await services.GetRequiredService<ISegmentModelVersionRepository>().InUseAsync(cancellationToken);
        RecordingDetection? kept = await services.GetRequiredService<IRecordingDetectionRepository>().FindAsync(id, cancellationToken);
        RecordingHearing? hearing = await services.GetRequiredService<IHeardWordsRepository>().FindHearingAsync(id, cancellationToken);
        RecordingSighting? sighting = await services.GetRequiredService<ISponsorSightingRepository>().FindFinishedAsync(id, cancellationToken);
        LearningDataBlock? captionLines = await services.GetRequiredService<ILearningDataRepository>().FindAsync(id, LearningDataKind.CaptionLines, 0, cancellationToken);

        return RecordingDetection.IsAwaited(record, kept, version.Number, hearing, sighting, captionLines?.WrittenAt)
            ? await DetectAsync(services, record, version, null, cancellationToken)
            : new SegmentDetectionLook(null, null);
    }

    public async Task<SegmentDetectionLook> LookAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        DateTime now = Now();
        SpareTimeVerdict verdict = SpareTime.Judge(await services.GetRequiredService<IOccupancyReader>().ReadAsync(now, cancellationToken), now);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return new SegmentDetectionLook(verdict, null);
        }

        SegmentModelVersion version = await services.GetRequiredService<ISegmentModelVersionRepository>().InUseAsync(cancellationToken);

        return await services.GetRequiredService<IDetectionWorklist>().NextAsync(version.Number, PassedOver, cancellationToken) is { } next
            ? await DetectAsync(services, next, version, verdict, cancellationToken)
            : new SegmentDetectionLook(verdict, null);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (await WaitAsync(waiting, stoppingToken))
        {
            if (matched.TryTake(out RecordingId? id))
            {
                await OnceAsync(token => DetectMatchedAsync(id, token), stoppingToken);

                continue;
            }

            SegmentDetectionLook? look = await OnceAsync(LookAsync, stoppingToken);

            waiting = look?.Detected is null ? settings.BetweenLooks : settings.AfterADetection;
        }
    }

    private async Task<SegmentDetectionLook> DetectAsync(
        IServiceProvider services,
        LearningExtraction record,
        SegmentModelVersion version,
        SpareTimeVerdict? verdict,
        CancellationToken cancellationToken)
    {
        RecordingDetection detection;

        try
        {
            SegmentDetecting detecting = services.GetRequiredService<SegmentDetecting>();
            (DateTime at, IReadOnlyList<LearningDataPart> parts) = await records.WhileNoCaptionLineIsWrittenAsync(
                async () => (Now(), await detecting.PartsAsync(record, cancellationToken)),
                cancellationToken);

            detection = await detecting.DetectAsync(record, parts, version, at, cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            PassOver(record.RecordingId, failure);

            return new SegmentDetectionLook(verdict, null);
        }

        await services.GetRequiredService<IRecordingDetectionRepository>().KeepAsync(detection, cancellationToken);

        return new SegmentDetectionLook(verdict, detection);
    }

    private void PassOver(RecordingId id, Exception failure)
    {
        lock (gate)
        {
            passedOver.Add(id);
        }

        logger.LogError(failure, "Recording {Recording} could not be detected; it is passed over until the app starts again.", id.Wire);
    }

    private async Task<SegmentDetectionLook?> OnceAsync(Func<CancellationToken, Task<SegmentDetectionLook>> detecting, CancellationToken stoppingToken)
    {
        SegmentDetectionLook? look = null;

        await rounds.RunAsync(
            async () =>
            {
                SegmentDetectionLook looked = await detecting(stoppingToken);

                Told(looked);
                look = looked;
            },
            stoppingToken);

        return look;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Task elapsed = Task.Delay(waiting, clock, either.Token);
        Task told = matched.WaitAsync(either.Token);

        await Task.WhenAny(elapsed, told);
        await either.CancelAsync();
        await Task.WhenAll(elapsed, told).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }

    private void Told(SegmentDetectionLook look)
    {
        if (look.Detected is not { } detected)
        {
            return;
        }

        logger.LogInformation(
            "Recording {Recording} was detected by version {Version} {Path}: {State}, {Stretches} stretch(es), breaks taking {Share:P1}.",
            detected.RecordingId.Wire,
            detected.ModelVersion,
            look.Verdict is null ? "as soon as it was matched" : "in spare time",
            detected.State,
            detected.Segments.Count,
            detected.CmShare);
    }
}

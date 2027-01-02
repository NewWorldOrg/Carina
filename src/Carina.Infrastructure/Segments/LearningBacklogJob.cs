using Carina.Domain.Captions;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record LearningBacklogLook(
    int Recovered,
    SpareTimeVerdict? Verdict,
    int Captioned,
    RecordingId? Importing,
    RecordingId? Began,
    int OutOfReach,
    RecordingId? Reading)
{
    public bool SaysAnything => Recovered > 0 || Captioned > 0 || Importing is not null || Began is not null;
}

public sealed class LearningBacklogJob(
    IServiceScopeFactory scopes,
    ILearningFollower follower,
    ReducedCopyImports imports,
    LearningRecords records,
    ICaptionRecords captions,
    IOutputRootMounts mounts,
    BoundedDiskReads reads,
    LearningBacklogSettings settings,
    TimeProvider clock,
    ILogger<LearningBacklogJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A look for recordings to read for their learning data");

    public const string LeftUnsettled = "the reading ended without settling its record";

    private readonly HashSet<RecordingId> toldBroken = [];

    private Run? run;

    public RecordingId? Reading => run?.Id;

    public async Task<LearningBacklogLook> LookAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        await ReapAsync(cancellationToken);

        if (run is { } running)
        {
            return await WatchAsync(scope, running, cancellationToken);
        }

        int putBack = await RecoverAsync(cancellationToken);

        DateTime now = Now();
        Occupancy occupancy = await scope.ServiceProvider.GetRequiredService<IOccupancyReader>().ReadAsync(now, cancellationToken);
        SpareTimeVerdict verdict = SpareTime.Judge(occupancy, now);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return new LearningBacklogLook(putBack, verdict, 0, null, null, 0, null);
        }

        ILearningBacklog backlog = scope.ServiceProvider.GetRequiredService<ILearningBacklog>();
        int captioned = await CaptionEachAsync(backlog, cancellationToken);
        RecordingId? importing = await BeginImportAsync(cancellationToken);
        (RecordingId? began, int outOfReach) = importing is null ? await BeginNextAsync(scope, backlog, cancellationToken) : (null, 0);

        return new LearningBacklogLook(putBack, verdict, captioned, importing, began, outOfReach, Reading);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        try
        {
            while (await WaitAsync(waiting, stoppingToken))
            {
                await LookOnceAsync(stoppingToken);
                waiting = run is null ? settings.BetweenLooks : settings.WhileReading;
            }
        }
        finally
        {
            await LetGoAsync();
        }
    }

    private async Task LookOnceAsync(CancellationToken stoppingToken)
    {
        await rounds.RunAsync(async () => Told(await LookAsync(stoppingToken)), stoppingToken);
    }

    private async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        int putBack = 0;

        foreach (LearningExtraction left in await records.ListAsync(LearningExtractionState.Reading, LearningFollowJob.MostRecoveredAtOnce, cancellationToken))
        {
            ExtractionChange change = await records.ChangeAsync(
                left.RecordingId,
                found => found.PutBack(LearningExtractionState.Reading, ExtractionVersion.Current, Now()),
                cancellationToken);

            putBack += change is ExtractionChange.Written ? 1 : 0;
        }

        return putBack;
    }

    private async Task<LearningBacklogLook> WatchAsync(
        AsyncServiceScope scope,
        Run running,
        CancellationToken cancellationToken)
    {
        RecordingId id = running.Id;

        if (running.Followed is not { } followed)
        {
            return new LearningBacklogLook(0, null, 0, null, null, 0, id);
        }

        RecordingStanding? standing = await scope.ServiceProvider.GetRequiredService<ILearningWorklist>().StandingAsync(id, cancellationToken);

        if (standing is null || !File.Exists(followed.Source))
        {
            followed.Went();
        }

        return new LearningBacklogLook(0, null, 0, null, null, 0, id);
    }

    private async Task<int> CaptionEachAsync(ILearningBacklog backlog, CancellationToken cancellationToken)
    {
        HashSet<RecordingId> seen = [];
        int captioned = 0;
        int passedOver = 0;

        while (true)
        {
            IReadOnlyList<UncaptionedRecording> page = await backlog.UncaptionedAsync(passedOver, settings.AtMostALook, cancellationToken);
            UncaptionedRecording[] fresh = [.. page.Where(next => seen.Add(next.Record.RecordingId))];

            foreach (UncaptionedRecording next in fresh)
            {
                bool kept = await CaptionAsync(next, cancellationToken);

                captioned += kept ? 1 : 0;
                passedOver += kept ? 0 : 1;
            }

            if (page.Count < settings.AtMostALook || fresh.Length is 0)
            {
                return captioned;
            }
        }
    }

    private async Task<bool> CaptionAsync(UncaptionedRecording next, CancellationToken cancellationToken)
    {
        DateTime readAt = Now();

        if (await PartsUnlessBrokenAsync(next, cancellationToken) is not { } parts)
        {
            return false;
        }

        await records.KeepPartsAsync(next.Record.RecordingId, parts, ExtractionVersion.Current, readAt, cancellationToken);
        toldBroken.Remove(next.Record.RecordingId);

        return true;
    }

    private async Task<IReadOnlyList<LearningDataPart>?> PartsUnlessBrokenAsync(UncaptionedRecording next, CancellationToken cancellationToken)
    {
        try
        {
            return await PartsAsync(next, cancellationToken);
        }
        catch (Exception broken) when (broken is not OperationCanceledException)
        {
            ToldOnce(next.Record.RecordingId, broken);

            return null;
        }
    }

    private async Task<IReadOnlyList<LearningDataPart>?> PartsAsync(UncaptionedRecording next, CancellationToken cancellationToken)
    {
        if (!next.HasCaptions)
        {
            return [LearningDataPart.OfCaptionLines(0, [])];
        }

        if (await captions.ReadAsync(next.Record.RecordingId, cancellationToken) is not { } taken)
        {
            ToldOnce(next.Record.RecordingId, null);

            return null;
        }

        IReadOnlyList<LearningDataPart> lines = CaptionLineStarts.Parts(taken, next.Record.ReadThrough);

        return next.LacksPresence ? [.. CaptionPresence.Parts(taken, next.Record.ReadThrough), .. lines] : lines;
    }

    private async Task<RecordingId?> BeginImportAsync(CancellationToken cancellationToken)
    {
        if (await imports.ClaimNextAsync(cancellationToken) is not { } copy)
        {
            return null;
        }

        CancellationTokenSource stopping = new();
        Task importing = Task.Run(() => imports.ImportAsync(copy, stopping.Token), CancellationToken.None);

        run = new Run(copy.Id, null, stopping, importing);

        return copy.Id;
    }

    private async Task<(RecordingId? Began, int OutOfReach)> BeginNextAsync(
        AsyncServiceScope scope,
        ILearningBacklog backlog,
        CancellationToken cancellationToken)
    {
        ProgrammeEndDomainService programmeEnds = scope.ServiceProvider.GetRequiredService<ProgrammeEndDomainService>();
        IReadOnlyList<OutputRoot> withinReach = [.. mounts.All().Select(mounted => mounted.Root)];
        int outOfReach = 0;
        int looked = 0;

        while (true)
        {
            IReadOnlyList<BackloggedRecording> page = await backlog.AwaitingAsync(withinReach, looked, settings.AtMostALook, cancellationToken);

            foreach (BackloggedRecording next in page)
            {
                if (await HeldSource.OfAsync(mounts, reads, next.Recording, cancellationToken) is not { } held)
                {
                    outOfReach++;

                    continue;
                }

                if (await BeganAsync(programmeEnds, next, held, cancellationToken) is { } claimed)
                {
                    return (claimed ? next.Recording.Id : null, outOfReach);
                }
            }

            if (page.Count < settings.AtMostALook)
            {
                return (null, outOfReach);
            }

            looked += page.Count;
        }
    }

    private async Task<bool?> BeganAsync(
        ProgrammeEndDomainService programmeEnds,
        BackloggedRecording next,
        HeldSource held,
        CancellationToken cancellationToken)
    {
        ExtractionChange? change = null;

        try
        {
            change = await ClaimAsync(programmeEnds, next, cancellationToken);
        }
        finally
        {
            if (change is not ExtractionChange.Written)
            {
                held.Dispose();
            }
        }

        if (change is ExtractionChange.Written)
        {
            Begin(next.Recording, held);

            return true;
        }

        if (change is not ExtractionChange.AnotherIsReading)
        {
            return null;
        }

        logger.LogWarning(
            "Recording {Recording} was not read for its learning data, because another recording is recorded as being read.",
            next.Recording.Id.Wire);

        return false;
    }

    private async Task<ExtractionChange> ClaimAsync(
        ProgrammeEndDomainService programmeEnds,
        BackloggedRecording next,
        CancellationToken cancellationToken)
    {
        Recording recording = next.Recording;

        if (next.Record is null)
        {
            ProgrammeCopy copy = ProgrammeCopy.Of(recording, await programmeEnds.EndsAtAsync(recording, cancellationToken));

            await records.AddAsync(LearningExtraction.Waiting(recording.Id, copy, Now()), cancellationToken);
        }

        return await records.ChangeAsync(recording.Id, record => Claimed(record, recording), cancellationToken);
    }

    private bool Claimed(LearningExtraction record, Recording recording)
    {
        if (!record.AwaitsReading(ExtractionVersion.Current, recording.StoppedAtActual))
        {
            return false;
        }

        record.ReadAwaited(ExtractionVersion.Current, recording.StoppedAtActual, Now());

        return true;
    }

    private void Begin(Recording recording, HeldSource held)
    {
        FollowedRecording read = FollowedRecording.Recorded(recording.Id, held.Path, recording.ServiceId, ExtractionVersion.Current);
        CancellationTokenSource stopping = new();
        Task running = Task.Run(() => ReadToTheEndAsync(read, held, stopping.Token), CancellationToken.None);

        run = new Run(recording.Id, read, stopping, running);
    }

    private async Task ReadToTheEndAsync(FollowedRecording read, HeldSource held, CancellationToken cancellationToken)
    {
        using HeldSource reading = held;

        await follower.FollowAsync(read, cancellationToken);
    }

    private async Task ReapAsync(CancellationToken cancellationToken)
    {
        if (run is not { Task.IsCompleted: true } ended)
        {
            return;
        }

        ExtractionChange change = await records.ChangeAsync(
            ended.Id,
            found => found.FailLeftReading(ExtractionFailure.Other, LeftUnsettled, Now()),
            cancellationToken);

        if (change is ExtractionChange.KeptMoving)
        {
            return;
        }

        run = null;
        ended.Stopping.Dispose();
        Told(ended, change is ExtractionChange.Written);
    }

    private async Task LetGoAsync()
    {
        if (run is not { } running)
        {
            return;
        }

        run = null;

        await running.Stopping.CancelAsync();
        await EndedAsync(running);
        running.Stopping.Dispose();
    }

    private static async Task EndedAsync(Run running)
        => await running.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> WaitAsync(TimeSpan waiting, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(waiting, clock, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        return true;
    }

    private void Told(Run ended, bool leftReading)
    {
        if (ended.Task.Exception is { } failure)
        {
            logger.LogError(failure, "Reading recording {Recording} for its learning data failed.", ended.Id.Wire);
        }

        if (leftReading)
        {
            logger.LogWarning("Reading recording {Recording} ended and left its record reading, so it is taken as failed.", ended.Id.Wire);
        }
    }

    private void ToldOnce(RecordingId id, Exception? broken)
    {
        if (!toldBroken.Add(id))
        {
            return;
        }

        logger.LogWarning(
            broken,
            "The record of the captions of recording {Recording} could not be read for its learning data, so the recording is passed over; "
            + "it is tried again at every look, and this is not written down again until it can be read.",
            id.Wire);
    }

    private void Told(LearningBacklogLook look)
    {
        if (!look.SaysAnything)
        {
            return;
        }

        logger.LogInformation(
            "A look for recordings to read for their learning data put back {Recovered} record(s) left reading, gave {Captioned} "
            + "recording(s) whether captions are shown and when each line of them starts, began importing {Importing}, began reading {Began}, "
            + "passed over {OutOfReach} recording(s) out of reach, and leaves {Reading} being read.",
            look.Recovered,
            look.Captioned,
            look.Importing?.Wire ?? "none",
            look.Began?.Wire ?? "none",
            look.OutOfReach,
            look.Reading?.Wire ?? "none");
    }

    private sealed record Run(RecordingId Id, FollowedRecording? Followed, CancellationTokenSource Stopping, Task Task);
}

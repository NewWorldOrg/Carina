using System.Collections.Concurrent;

using Carina.Domain.Captions;
using Carina.Domain.Events;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

using Worked = Carina.Infrastructure.Recordings.RecordingWorked<Carina.Domain.Recordings.CaptionState>;

namespace Carina.Infrastructure.Captions;

public sealed class CaptionJob(
    IServiceScopeFactory scopes,
    ICaptionTranscriber transcriber,
    CaptionShelf shelf,
    CaptionSettings settings,
    IOutputRootMounts mounts,
    RecordingSources sources,
    RecordingReadTurn turn,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<CaptionJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A caption pass");

    private readonly ConcurrentDictionary<RecordingId, int> retakesFailed = new();

    private readonly LostOutputRoots lostRoots = new();

    private CaptionPass? lastTold;

    private int running;

    public async Task<CaptionPass> RunAsync(CancellationToken cancellationToken)
    {
        if (!settings.KeepsAnything)
        {
            return CaptionPass.RefusedBecauseThereIsNowhereToKeepThem();
        }

        if (Interlocked.CompareExchange(ref running, 1, 0) is not 0)
        {
            return CaptionPass.RefusedBecauseOneIsRunning();
        }

        try
        {
            return await PassAsync(cancellationToken);
        }
        finally
        {
            Interlocked.Exchange(ref running, 0);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.KeepsAnything)
        {
            logger.LogWarning("No directory is configured for captions, so none is ever taken from a recording.");

            return;
        }

        TimeSpan waiting = settings.BeforeFirstPass;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(waiting, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            waiting = settings.BetweenPasses;

            if (await rounds.RunAsync(() => RunAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private async Task<CaptionPass> PassAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        ICaptionWorklist worklist = scope.ServiceProvider.GetRequiredService<ICaptionWorklist>();
        IBusynessReader busyness = scope.ServiceProvider.GetRequiredService<IBusynessReader>();
        CaptionRequeue requeued = await RequeueLostAsync(
            scope.ServiceProvider.GetRequiredService<CaptionRequeueDomainService>(),
            cancellationToken);
        IReadOnlyList<OutputRoot> known = [.. mounts.All().Select(mounted => mounted.Root)];
        RecordingPassTally<CaptionState> tally = new();

        await TakeAllAsync(
            withinReach => worklist.AwaitingAsync(withinReach, settings.AtMostAPass, cancellationToken),
            subject => TakeAsync(worklist, subject, false, cancellationToken),
            busyness,
            known,
            tally,
            cancellationToken);

        int takenFirst = tally.Read;

        await TakeAllAsync(
            withinReach => TextlessAsync(worklist, requeued.StillReady, withinReach, cancellationToken),
            subject => TakeAsync(worklist, subject, true, cancellationToken),
            busyness,
            known,
            tally,
            cancellationToken);

        int outOfReach = await worklist.WaitingOutOfReachAsync(
            tally.StillWithinReach(sources.NotSetAside(known)),
            cancellationToken);

        if (!tally.GaveWay)
        {
            Told(await scope.ServiceProvider
                .GetRequiredService<IArtefactCaptioning>()
                .CaptionAsync(settings.AtMostAPass, busy => BusyAsync(busyness, busy), cancellationToken));
        }

        CaptionPass pass = CaptionPass.Of(
            tally.Read,
            tally.TalliedAs(CaptionState.Ready),
            tally.TalliedAs(CaptionState.Absent),
            tally.TalliedAs(CaptionState.Failed),
            outOfReach,
            tally.GaveWay,
            requeued.Requeued,
            tally.Read - takenFirst);

        if (pass.Settled > 0 || pass.Requeued > 0)
        {
            events.Signal(AppEventName.Recordings);
        }

        Told(pass);

        return pass;
    }

    private async Task TakeAllAsync(
        Func<IReadOnlyList<OutputRoot>, Task<IReadOnlyList<CaptionSubject>>> waiting,
        Func<CaptionSubject, Task<Worked>> take,
        IBusynessReader busyness,
        IReadOnlyList<OutputRoot> known,
        RecordingPassTally<CaptionState> tally,
        CancellationToken cancellationToken)
    {
        bool aDiskWentAway = true;

        while (aDiskWentAway && !tally.GaveWay && tally.Read < settings.AtMostAPass)
        {
            int disksAwayBefore = tally.DisksAway;
            IReadOnlyList<CaptionSubject> queued = await waiting(tally.StillWithinReach(sources.NotSetAside(known)));

            await TakeEachAsync(
                [.. queued.Where(subject => tally.IsStillToTake(subject.Id, subject.Root)).Take(settings.AtMostAPass - tally.Read)],
                take,
                busyness,
                tally,
                cancellationToken);

            aDiskWentAway = tally.DisksAway > disksAwayBefore;
        }
    }

    private async Task TakeEachAsync(
        IReadOnlyList<CaptionSubject> subjects,
        Func<CaptionSubject, Task<Worked>> take,
        IBusynessReader busyness,
        RecordingPassTally<CaptionState> tally,
        CancellationToken cancellationToken)
    {
        foreach (CaptionSubject subject in subjects.Where(subject => tally.IsStillToTake(subject.Id, subject.Root)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await TakenInTurnAsync(subject, take, busyness, cancellationToken) is not { } worked)
            {
                tally.GiveWay(subjects.Count(left => tally.IsStillToTake(left.Id, left.Root)));

                return;
            }

            tally.Count(subject.Id, worked);
        }
    }

    private async Task<Worked?> TakenInTurnAsync(
        CaptionSubject subject,
        Func<CaptionSubject, Task<Worked>> take,
        IBusynessReader busyness,
        CancellationToken cancellationToken)
    {
        if (await BusyAsync(busyness, cancellationToken))
        {
            return null;
        }

        using IDisposable reading = await turn.TakeAsync(cancellationToken);

        if (await BusyAsync(busyness, cancellationToken))
        {
            return null;
        }

        using RecordingRead held = mounts.Reads.Begin(subject.Id, subject.Root);

        return await take(subject with { Root = held.Root });
    }

    private async Task<IReadOnlyList<CaptionSubject>> TextlessAsync(
        ICaptionWorklist worklist,
        IReadOnlyList<RecordingId> ready,
        IReadOnlyList<OutputRoot> withinReach,
        CancellationToken cancellationToken)
    {
        IReadOnlySet<string> textless = shelf.Textless();
        RecordingId[] among =
        [
            .. ready.Where(id => textless.Contains(id.Wire)
                                 && retakesFailed.GetValueOrDefault(id) < CaptionSettings.TriesAtMost),
        ];

        return among.Length is 0
            ? []
            : await worklist.ReadyAmongAsync(among, withinReach, settings.AtMostAPass, cancellationToken);
    }

    private async Task<CaptionRequeue> RequeueLostAsync(
        CaptionRequeueDomainService requeue,
        CancellationToken cancellationToken)
    {
        CaptionRequeue requeued = await requeue.RequeueLostAsync(cancellationToken);

        if (requeued.Requeued > 0)
        {
            logger.LogWarning(
                "{Lost} recording(s) said their captions were ready and no record of them was on the shelf, so they are taken again.",
                requeued.Requeued);
        }

        return requeued;
    }

    private async Task<bool> BusyAsync(IBusynessReader busyness, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;

        return Idleness.Judge(await busyness.ReadAsync(now, cancellationToken), now) is not IdleVerdict.Idle;
    }

    private void Told(ArtefactCaptioningRound round)
    {
        if (round.Read is 0)
        {
            return;
        }

        logger.LogInformation(
            "A caption pass read {Read} artefact(s) for a text track of captions: {Added} given one, {Withheld} given none, "
            + "{Failed} failed{Yielded}.",
            round.Read,
            round.Added,
            round.Withheld,
            round.Failed,
            round.Yielded ? ", and it stopped because something is being recorded or watched" : string.Empty);
    }

    private void Told(CaptionPass pass)
    {
        if (pass.Read is 0 && pass.OutOfReach is 0 && pass.Requeued is 0)
        {
            return;
        }

        logger.Log(
            pass.Settled > 0 || pass.Requeued > 0 || !SaysTheSameAs(lastTold, pass) ? LogLevel.Information : LogLevel.Debug,
            "A caption pass read {Read} recording(s): {Kept} kept, {Absent} without captions, {Failed} failed, "
            + "{OutOfReach} left unread under a root out of reach, {Requeued} put back to be taken again, "
            + "{Retaken} of those read taken again for their text.",
            pass.Read,
            pass.Kept,
            pass.Absent,
            pass.Failed,
            pass.OutOfReach,
            pass.Requeued,
            pass.Retaken);
        lastTold = pass;

        if (pass.Yielded)
        {
            logger.LogDebug(
                "The caption pass stopped with {Left} recording(s) left, because something is being recorded or watched.",
                pass.LeftForNextTime);
        }
    }

    private static bool SaysTheSameAs(CaptionPass? before, CaptionPass pass)
        => before is not null
           && before.Read == pass.Read
           && before.Kept == pass.Kept
           && before.Absent == pass.Absent
           && before.Failed == pass.Failed
           && before.OutOfReach == pass.OutOfReach
           && before.Requeued == pass.Requeued
           && before.Retaken == pass.Retaken;

    private async Task<Worked> TakeAsync(
        ICaptionWorklist worklist,
        CaptionSubject subject,
        bool retaking,
        CancellationToken cancellationToken)
    {
        try
        {
            return retaking
                ? await RetakenAsync(worklist, subject, cancellationToken)
                : await TranscribedAsync(worklist, subject, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception failure) when (retaking)
        {
            return LeftAsItWas(subject.Id, $"it threw {failure.GetType().Name}", failure);
        }
        catch (Exception failure)
        {
            try
            {
                return await FailedAsync(worklist, subject.Id, cancellationToken);
            }
            finally
            {
                logger.LogError(
                    failure,
                    "Taking the captions of recording {Recording} threw, which leaves the recording itself untouched "
                    + "and counts as a failure.",
                    subject.Id.Wire);
            }
        }
    }

    private Task<Worked> FailedAsync(
        ICaptionWorklist worklist,
        RecordingId id,
        CancellationToken cancellationToken)
        => SettledAsync(worklist, id, CaptionState.Failed, null, cancellationToken);

    private async Task<Worked> SettledAsync(
        ICaptionWorklist worklist,
        RecordingId id,
        CaptionState state,
        int? pictures,
        CancellationToken cancellationToken)
    {
        if (await worklist.CaptionAsync(id, state, pictures, cancellationToken))
        {
            return Worked.Settling(state);
        }

        logger.LogInformation(
            "Recording {Recording} went while its captions were being taken, so nothing is kept for it.",
            id.Wire);

        shelf.Forget(id);

        return Worked.LeftAsItWas;
    }

    private async Task<Worked> RetakenAsync(
        ICaptionWorklist worklist,
        CaptionSubject subject,
        CancellationToken cancellationToken)
    {
        Looked looked = await LookForAsync(subject, cancellationToken);

        if (looked.LeftUnread is { } unread)
        {
            return unread;
        }

        if (looked.File is not { } file)
        {
            return LeftAsItWas(subject.Id, "its file is not within reach");
        }

        CaptionTranscription transcription = await transcriber.TranscribeAsync(file.FullName, subject.Service, cancellationToken);

        if (transcription.Record is not { } record)
        {
            return LeftAsItWas(subject.Id, transcription.Fault is { } fault ? $"{fault}: {transcription.Note}" : "nothing was drawn this time");
        }

        await shelf.KeepAsync(subject.Id, record, cancellationToken);
        retakesFailed.TryRemove(subject.Id, out _);

        return await SettledAsync(worklist, subject.Id, CaptionState.Ready, record.Pictures, cancellationToken);
    }

    private Worked LeftAsItWas(RecordingId id, string why, Exception? thrown = null)
    {
        int failed = retakesFailed.AddOrUpdate(id, 1, (_, before) => before + 1);

        logger.LogWarning(
            thrown,
            "The captions of recording {Recording} could not be taken again for their text ({Why}); the record kept "
            + "before stays and the recording stays ready. That is {Failed} of the {Most} times it is tried while this process runs.",
            id.Wire,
            why,
            failed,
            CaptionSettings.TriesAtMost);

        return Worked.LeftAsItWas;
    }

    private async Task<Worked> TranscribedAsync(
        ICaptionWorklist worklist,
        CaptionSubject subject,
        CancellationToken cancellationToken)
    {
        Looked looked = await LookForAsync(subject, cancellationToken);

        if (looked.LeftUnread is { } unread)
        {
            return unread;
        }

        if (looked.File is not { } file)
        {
            return await AbsentAsync(worklist, subject.Id, cancellationToken);
        }

        CaptionTranscription transcription = await transcriber.TranscribeAsync(file.FullName, subject.Service, cancellationToken);

        if (transcription.Fault is { } fault)
        {
            logger.LogWarning(
                "The captions of recording {Recording} could not be taken: {Fault}. {Note}",
                subject.Id.Wire,
                fault,
                transcription.Note);

            return await FailedAsync(worklist, subject.Id, cancellationToken);
        }

        if (transcription.Record is not { } record)
        {
            return await AbsentAsync(worklist, subject.Id, cancellationToken);
        }

        await shelf.KeepAsync(subject.Id, record, cancellationToken);

        return await SettledAsync(worklist, subject.Id, CaptionState.Ready, record.Pictures, cancellationToken);
    }

    private async Task<Looked> LookForAsync(CaptionSubject subject, CancellationToken cancellationToken)
    {
        if (Mounted(subject.Root) is not { } root)
        {
            logger.LogWarning(
                "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                + "so recording {Recording} keeps its place in the queue.",
                subject.Root.Value,
                subject.Id.Wire);

            return new Looked(null, Worked.LeftAsItWas);
        }

        string source = Path.Combine(root, subject.FileName.Value);

        if (!File.Exists(source) && LostOutputRoots.Look(root) is { HoldsAnything: false } look)
        {
            return new Looked(null, await HoldingNothingAsync(subject, look.Unreadable, cancellationToken));
        }

        RecordingSource found = await sources.FindAsync(subject.Root, subject.FileName, cancellationToken);

        if (found.Standing is RecordingSourceStanding.OutOfReach)
        {
            return new Looked(null, DiskAway(subject));
        }

        if (lostRoots.CameBack(subject.Root))
        {
            logger.LogInformation(
                "Output root {Root} holds files again; the recordings that waited under it are read from now on.",
                subject.Root.Value);
        }

        return new Looked(found.File, null);
    }

    private async Task<Worked> HoldingNothingAsync(
        CaptionSubject subject,
        Exception? unreadable,
        CancellationToken cancellationToken)
    {
        OutputRootSecondLook look = await mounts.LookAgainAsync(subject.Root, cancellationToken);

        return look.Standing is SecondLookStanding.Unseen or SecondLookStanding.Unanswered
            ? DiskAway(subject)
            : LostMount(subject, unreadable);
    }

    private Worked DiskAway(CaptionSubject subject)
    {
        logger.LogInformation(
            "Recording {Recording} was not found under output root {Root}, and that root is not within reach of "
            + "this process, so the recording keeps its place in the queue and is not held to have no captions.",
            subject.Id.Wire,
            subject.Root.Value);

        return Worked.FindingAway(subject.Root);
    }

    private async Task<Worked> AbsentAsync(
        ICaptionWorklist worklist,
        RecordingId id,
        CancellationToken cancellationToken)
    {
        shelf.Forget(id);

        return await SettledAsync(worklist, id, CaptionState.Absent, null, cancellationToken);
    }

    private Worked LostMount(CaptionSubject subject, Exception? unreadable)
    {
        LogLevel level = lostRoots.IsNews(subject.Root, unreadable) ? LogLevel.Warning : LogLevel.Debug;

        if (unreadable is null)
        {
            logger.Log(
                level,
                "Output root {Root} holds nothing at all, which is what it looks like when its mount has gone, "
                + "so recording {Recording} keeps its place in the queue.",
                subject.Root.Value,
                subject.Id.Wire);

            return Worked.FindingAway(subject.Root);
        }

        logger.Log(
            level,
            unreadable,
            "Output root {Root} could not be read, so recording {Recording} keeps its place in the queue.",
            subject.Root.Value,
            subject.Id.Wire);

        return Worked.FindingAway(subject.Root);
    }

    private string? Mounted(OutputRoot root) => mounts.WhereIs(root);

    private readonly record struct Looked(FileInfo? File, Worked? LeftUnread);
}

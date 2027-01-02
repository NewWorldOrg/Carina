using Carina.Domain.Captions;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Events;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Captions;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

using Worked = Carina.Infrastructure.Recordings.RecordingWorked<Carina.Domain.DataBroadcast.DataBroadcastState>;

namespace Carina.Infrastructure.DataBroadcast;

public sealed class DataBroadcastJob(
    IServiceScopeFactory scopes,
    IDataBroadcastTaker taker,
    DataBroadcastShelf shelf,
    CaptionSettings settings,
    IOutputRootMounts mounts,
    RecordingSources sources,
    RecordingReadTurn turn,
    IAppEventPublisher events,
    TimeProvider clock,
    ILogger<DataBroadcastJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A data broadcast pass");

    private readonly LostOutputRoots lostRoots = new();

    private DataBroadcastPass? lastTold;

    private int running;

    public async Task<DataBroadcastPass> RunAsync(CancellationToken cancellationToken)
    {
        if (!shelf.KeepsAnything)
        {
            return DataBroadcastPass.RefusedBecauseThereIsNowhereToKeepThem();
        }

        if (Interlocked.CompareExchange(ref running, 1, 0) is not 0)
        {
            return DataBroadcastPass.RefusedBecauseOneIsRunning();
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
        if (!shelf.KeepsAnything)
        {
            logger.LogWarning("No directory is configured for captions, so no data broadcast is ever taken from a recording.");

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

    private async Task<DataBroadcastPass> PassAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IDataBroadcastWorklist worklist = scope.ServiceProvider.GetRequiredService<IDataBroadcastWorklist>();
        IBusynessReader busyness = scope.ServiceProvider.GetRequiredService<IBusynessReader>();
        int caughtUp = await worklist.CatchUpEndedAsync(cancellationToken);

        if (await BusyAsync(busyness, cancellationToken))
        {
            return Finished(DataBroadcastPass.YieldedBeforeReadingAnything(caughtUp));
        }

        int requeued = caughtUp
                       + await worklist.RetryFailedAsync(cancellationToken)
                       + await RequeueLostAsync(scope.ServiceProvider.GetRequiredService<DataBroadcastRequeueDomainService>(), cancellationToken);
        IReadOnlyList<OutputRoot> known = [.. mounts.All().Select(mounted => mounted.Root)];
        RecordingPassTally<DataBroadcastState> tally = new();
        bool aDiskWentAway = true;

        while (aDiskWentAway && !tally.GaveWay && tally.Read < settings.AtMostAPass)
        {
            int disksAwayBefore = tally.DisksAway;
            IReadOnlyList<DataBroadcastSubject> queued = await worklist.AwaitingAsync(
                tally.StillWithinReach(sources.NotSetAside(known)),
                settings.AtMostAPass,
                cancellationToken);

            await TakeEachAsync(
                worklist,
                busyness,
                [.. queued.Where(subject => tally.IsStillToTake(subject.Id, subject.Root)).Take(settings.AtMostAPass - tally.Read)],
                tally,
                cancellationToken);

            aDiskWentAway = tally.DisksAway > disksAwayBefore;
        }

        return Finished(DataBroadcastPass.Of(
            tally.Read,
            tally.TalliedAs(DataBroadcastState.Made),
            tally.TalliedAs(DataBroadcastState.Missing),
            tally.TalliedAs(DataBroadcastState.Failed),
            await worklist.WaitingOutOfReachAsync(tally.StillWithinReach(sources.NotSetAside(known)), cancellationToken),
            tally.GaveWay,
            requeued));
    }

    private async Task TakeEachAsync(
        IDataBroadcastWorklist worklist,
        IBusynessReader busyness,
        IReadOnlyList<DataBroadcastSubject> subjects,
        RecordingPassTally<DataBroadcastState> tally,
        CancellationToken cancellationToken)
    {
        foreach (DataBroadcastSubject subject in subjects.Where(subject => tally.IsStillToTake(subject.Id, subject.Root)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await TakenInTurnAsync(worklist, busyness, subject, cancellationToken) is not { } worked)
            {
                tally.GiveWay(subjects.Count(left => tally.IsStillToTake(left.Id, left.Root)));

                return;
            }

            tally.Count(subject.Id, worked);
        }
    }

    private async Task<Worked?> TakenInTurnAsync(
        IDataBroadcastWorklist worklist,
        IBusynessReader busyness,
        DataBroadcastSubject subject,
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

        return await TakeAsync(worklist, subject with { Root = held.Root }, cancellationToken);
    }

    private DataBroadcastPass Finished(DataBroadcastPass pass)
    {
        if (pass.Settled > 0 || pass.Requeued > 0)
        {
            events.Signal(AppEventName.Recordings);
        }

        Told(pass);

        return pass;
    }

    private async Task<int> RequeueLostAsync(DataBroadcastRequeueDomainService requeue, CancellationToken cancellationToken)
    {
        int requeued = await requeue.RequeueLostAsync(cancellationToken);

        if (requeued > 0)
        {
            logger.LogWarning(
                "{Lost} recording(s) said the record of their data broadcast was made and none was on the shelf, so it is taken again.",
                requeued);
        }

        return requeued;
    }

    private async Task<bool> BusyAsync(IBusynessReader busyness, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;

        return Idleness.Judge(await busyness.ReadAsync(now, cancellationToken), now) is not IdleVerdict.Idle;
    }

    private async Task<Worked> TakeAsync(
        IDataBroadcastWorklist worklist,
        DataBroadcastSubject subject,
        CancellationToken cancellationToken)
    {
        try
        {
            return await TakenAsync(worklist, subject, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception failure)
        {
            try
            {
                return await SettledAsync(
                    worklist.FailedAsync(subject.Id, cancellationToken),
                    subject.Id,
                    DataBroadcastState.Failed,
                    false);
            }
            finally
            {
                logger.LogError(
                    failure,
                    "Taking the data broadcast of recording {Recording} threw, which leaves the recording itself untouched "
                    + "and counts as a failure.",
                    subject.Id.Wire);
            }
        }
    }

    private async Task<Worked> TakenAsync(
        IDataBroadcastWorklist worklist,
        DataBroadcastSubject subject,
        CancellationToken cancellationToken)
    {
        if (Mounted(subject.Root) is not { } root)
        {
            logger.LogWarning(
                "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                + "so recording {Recording} keeps its place in the queue.",
                subject.Root.Value,
                subject.Id.Wire);

            return Worked.LeftAsItWas;
        }

        string source = Path.Combine(root, subject.FileName.Value);

        if (!File.Exists(source) && LostOutputRoots.Look(root) is { HoldsAnything: false } look)
        {
            return await HoldingNothingAsync(subject, look.Unreadable, cancellationToken);
        }

        RecordingSource found = await sources.FindAsync(subject.Root, subject.FileName, cancellationToken);

        if (found.Standing is RecordingSourceStanding.OutOfReach)
        {
            return DiskAway(subject);
        }

        if (lostRoots.CameBack(subject.Root))
        {
            logger.LogInformation(
                "Output root {Root} holds files again; the recordings that waited under it are read from now on.",
                subject.Root.Value);
        }

        if (found.File is not { } file)
        {
            return await WithoutItsFileAsync(worklist, subject.Id, cancellationToken);
        }

        DataBroadcastTaking taking = await taker.TakeAsync(file.FullName, subject.Service, cancellationToken);

        if (taking.Fault is { } fault)
        {
            logger.LogWarning(
                "The data broadcast of recording {Recording} could not be taken: {Fault}. {Note}",
                subject.Id.Wire,
                fault,
                taking.Note);

            return await SettledAsync(worklist.FailedAsync(subject.Id, cancellationToken), subject.Id, DataBroadcastState.Failed, false);
        }

        Worked kept = await KeptAsync(worklist, subject.Id, taking.Record, cancellationToken);

        foreach (DroppedCarousel dropped in taking.Dropped)
        {
            logger.LogWarning(
                "The data broadcast of recording {Recording} was taken without carousel {Tag}: {Reason}.",
                subject.Id.Wire,
                dropped.Tag,
                dropped.Reason);
        }

        return kept;
    }

    private async Task<Worked> KeptAsync(
        IDataBroadcastWorklist worklist,
        RecordingId id,
        DataBroadcastRecord? record,
        CancellationToken cancellationToken)
    {
        if (record is null)
        {
            shelf.Forget(id);

            return await SettledAsync(worklist.TakenAsync(id, 0, cancellationToken), id, DataBroadcastState.Missing, false);
        }

        await shelf.KeepAsync(id, record, cancellationToken);

        return await SettledAsync(worklist.TakenAsync(id, record.Modules, cancellationToken), id, DataBroadcastState.Made, true);
    }

    private async Task<Worked> WithoutItsFileAsync(
        IDataBroadcastWorklist worklist,
        RecordingId id,
        CancellationToken cancellationToken)
    {
        if (await shelf.ReadAsync(id, cancellationToken) is { Modules: > 0 } kept)
        {
            logger.LogInformation(
                "The file of recording {Recording} is no longer on the disk, and the record of its data broadcast taken before is kept.",
                id.Wire);

            return await SettledAsync(worklist.TakenAsync(id, kept.Modules, cancellationToken), id, DataBroadcastState.Made, false);
        }

        return await SettledAsync(worklist.TakenAsync(id, 0, cancellationToken), id, DataBroadcastState.Missing, false);
    }

    private async Task<Worked> SettledAsync(Task<bool> keeping, RecordingId id, DataBroadcastState state, bool written)
    {
        if (await keeping)
        {
            return Worked.Settling(state);
        }

        logger.LogInformation(
            "Recording {Recording} went while its data broadcast was being taken, so nothing is kept for it.",
            id.Wire);

        if (written)
        {
            shelf.Forget(id);
        }

        return Worked.LeftAsItWas;
    }

    private async Task<Worked> HoldingNothingAsync(
        DataBroadcastSubject subject,
        Exception? unreadable,
        CancellationToken cancellationToken)
    {
        OutputRootSecondLook look = await mounts.LookAgainAsync(subject.Root, cancellationToken);

        return look.Standing is SecondLookStanding.Unseen or SecondLookStanding.Unanswered
            ? DiskAway(subject)
            : LostMount(subject, unreadable);
    }

    private Worked DiskAway(DataBroadcastSubject subject)
    {
        logger.LogInformation(
            "Recording {Recording} was not found under output root {Root}, and that root is not within reach of "
            + "this process, so the recording keeps its place in the queue and is not held to have lost its file.",
            subject.Id.Wire,
            subject.Root.Value);

        return Worked.FindingAway(subject.Root);
    }

    private Worked LostMount(DataBroadcastSubject subject, Exception? unreadable)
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

    private void Told(DataBroadcastPass pass)
    {
        if (pass.Read is 0 && pass.OutOfReach is 0 && pass.Requeued is 0)
        {
            return;
        }

        logger.Log(
            pass.Settled > 0 || pass.Requeued > 0 || !SaysTheSameAs(lastTold, pass) ? LogLevel.Information : LogLevel.Debug,
            "A data broadcast pass read {Read} recording(s): {Made} made, {Missing} without a data broadcast, "
            + "{Failed} failed, {OutOfReach} left unread under a root out of reach, {Requeued} put back to be taken again.",
            pass.Read,
            pass.Made,
            pass.Missing,
            pass.Failed,
            pass.OutOfReach,
            pass.Requeued);
        lastTold = pass;

        if (pass.Yielded)
        {
            logger.LogDebug(
                "The data broadcast pass stopped with {Left} recording(s) left, because something is being recorded, "
                + "watched or about to be recorded.",
                pass.LeftForNextTime);
        }
    }

    private static bool SaysTheSameAs(DataBroadcastPass? before, DataBroadcastPass pass)
        => before is not null
           && before.Read == pass.Read
           && before.Made == pass.Made
           && before.Missing == pass.Missing
           && before.Failed == pass.Failed
           && before.OutOfReach == pass.OutOfReach
           && before.Requeued == pass.Requeued;

    private string? Mounted(OutputRoot root) => mounts.WhereIs(root);
}

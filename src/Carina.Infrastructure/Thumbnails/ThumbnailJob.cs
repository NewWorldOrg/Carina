using System.Threading.Channels;

using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Thumbnails;

public sealed class ThumbnailJob(
    IServiceScopeFactory scopes,
    IThumbnailRenderer renderer,
    ThumbnailSettings settings,
    IOutputRootMounts mounts,
    RecordingSources sources,
    TimeProvider clock,
    ILogger<ThumbnailJob> logger) : BackgroundService, IThumbnailRemaker
{
    private readonly JobRounds rounds = new(logger, clock, "A thumbnail pass");

    public const string Extension = ".jpg";

    private readonly SemaphoreSlim oneAtATime = new(1, 1);

    private readonly Channel<bool> nudges = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private int running;

    public void Nudge() => nudges.Writer.TryWrite(true);

    public async Task<ThumbnailPass> RunAsync(CancellationToken cancellationToken)
    {
        if (!settings.DrawsAnything)
        {
            return ThumbnailPass.RefusedBecauseThereIsNowhereToPutThem();
        }

        if (Interlocked.CompareExchange(ref running, 1, 0) is not 0)
        {
            return ThumbnailPass.RefusedBecauseOneIsRunning();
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

    public async Task<ThumbnailRemake> RemakeAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (!settings.DrawsAnything)
        {
            return ThumbnailRemake.NowhereToPutThem;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IThumbnailWorklist worklist = scope.ServiceProvider.GetRequiredService<IThumbnailWorklist>();
        ThumbnailSubject? subject = await worklist.AskAgainAsync(id, cancellationToken);

        if (subject is null)
        {
            return ThumbnailRemake.NothingToAskAbout;
        }

        return (await WorkOnAsync(worklist, subject, cancellationToken)).Settled switch
        {
            ThumbnailState.Ready => ThumbnailRemake.Drawn,
            ThumbnailState.Skipped => ThumbnailRemake.Skipped,
            ThumbnailState.Failed => ThumbnailRemake.Failed,
            _ => ThumbnailRemake.OutOfReach,
        };
    }

    public async Task<ThumbnailAskedAgain> AskAgainAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (!settings.DrawsAnything)
        {
            return ThumbnailAskedAgain.NowhereToPutThem;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IThumbnailWorklist worklist = scope.ServiceProvider.GetRequiredService<IThumbnailWorklist>();

        return await worklist.AskAgainAsync(id, cancellationToken) is null
            ? ThumbnailAskedAgain.NothingToAskAbout
            : ThumbnailAskedAgain.Queued;
    }

    public override void Dispose()
    {
        oneAtATime.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.DrawsAnything)
        {
            logger.LogWarning(
                "No directory is configured for thumbnails, so no recording is ever illustrated.");

            return;
        }

        TimeSpan waiting = settings.BeforeFirstPass;
        Task nudged = nudges.Reader.ReadAsync(stoppingToken).AsTask();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await await Task.WhenAny(Task.Delay(waiting, clock, stoppingToken), nudged);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (nudged.IsCompleted)
            {
                nudged = nudges.Reader.ReadAsync(stoppingToken).AsTask();
            }

            waiting = settings.BetweenPasses;

            if (await rounds.RunAsync(async () => Told(await RunAsync(stoppingToken)), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private void Told(ThumbnailPass pass)
    {
        if (pass.LeftForNextTime > 0)
        {
            logger.LogWarning(
                "{Left} of the {Read} recording(s) this pass read are still without a picture and are tried again.",
                pass.LeftForNextTime,
                pass.Read);
        }

        if (pass.OnDisksAway > 0)
        {
            logger.LogInformation(
                "{Away} recording(s) are waiting for a picture under an output root this process knows and does not "
                + "find now, as when its disk is not attached, so they are left unread and tried again once it is back.",
                pass.OnDisksAway);
        }

        if (pass.UnderRootsNothingNames > 0)
        {
            logger.LogWarning(
                "{OutOfReach} recording(s) are waiting for a picture under an output root nothing tells this process "
                + "where to find, so they are not read at all until it is mounted.",
                pass.UnderRootsNothingNames);
        }
    }

    private async Task<ThumbnailPass> PassAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IThumbnailWorklist worklist = scope.ServiceProvider.GetRequiredService<IThumbnailWorklist>();
        IReadOnlyList<OutputRoot> known = [.. mounts.All().Select(mounted => mounted.Root)];
        PassTally tally = new();
        bool aDiskWentAway = true;

        while (aDiskWentAway && tally.Read < settings.AtMostAPass)
        {
            aDiskWentAway = await ReadOnAsync(worklist, known, tally, cancellationToken);
        }

        IReadOnlyList<OutputRoot> withinReach = tally.StillWithinReach(sources.NotSetAside(known));
        int outOfReach = await worklist.WaitingOutOfReachAsync(withinReach, cancellationToken);
        int nowhere = withinReach.Count == known.Count
            ? outOfReach
            : Math.Min(outOfReach, await worklist.WaitingOutOfReachAsync(known, cancellationToken));

        logger.Log(
            tally.Read == 0 && outOfReach == 0 ? LogLevel.Debug : LogLevel.Information,
            "A thumbnail pass read {Read} recording(s): {Drawn} drawn, {Skipped} skipped, {Failed} failed, "
            + "{OutOfReach} left unread under a root out of reach.",
            tally.Read,
            tally.Drawn,
            tally.Skipped,
            tally.Failed,
            outOfReach);

        return ThumbnailPass.Of(tally.Read, tally.Drawn, tally.Skipped, tally.Failed, outOfReach, outOfReach - nowhere);
    }

    private async Task<bool> ReadOnAsync(
        IThumbnailWorklist worklist,
        IReadOnlyList<OutputRoot> known,
        PassTally tally,
        CancellationToken cancellationToken)
    {
        int disksAwayBefore = tally.DisksAway;
        IReadOnlyList<ThumbnailSubject> awaiting = await worklist.AwaitingAsync(
            tally.StillWithinReach(sources.NotSetAside(known)),
            settings.AtMostAPass - tally.Read,
            cancellationToken);

        foreach (ThumbnailSubject subject in awaiting)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (tally.IsStillToTake(subject))
            {
                tally.Count(subject.Id, await WorkOnAsync(worklist, subject, cancellationToken));
            }
        }

        return tally.DisksAway > disksAwayBefore;
    }

    private async Task<Worked> WorkOnAsync(
        IThumbnailWorklist worklist,
        ThumbnailSubject subject,
        CancellationToken cancellationToken)
    {
        await oneAtATime.WaitAsync(cancellationToken);

        try
        {
            using RecordingRead reading = mounts.Reads.Begin(subject.Id, subject.Root);

            return await DrawAsync(worklist, subject with { Root = reading.Root }, cancellationToken);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    private async Task<Worked> DrawAsync(
        IThumbnailWorklist worklist,
        ThumbnailSubject subject,
        CancellationToken cancellationToken)
    {
        try
        {
            ThumbnailPlan plan = ThumbnailPlan.For(subject, settings);

            if (plan.Intent is ThumbnailIntent.Skip)
            {
                await worklist.IllustrateAsync(subject.Id, ThumbnailState.Skipped, null, cancellationToken);

                return Worked.Settling(ThumbnailState.Skipped);
            }

            if (Mounted(subject.Root) is not { } source)
            {
                logger.LogWarning(
                    "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                    + "so recording {Recording} keeps its place in the queue.",
                    subject.Root.Value,
                    subject.Id.Wire);

                return Worked.LeftAsItWas;
            }

            if (await RenderedAsync(subject, source, plan, cancellationToken) is not { } render)
            {
                return Worked.FindingAway(subject.Root);
            }

            if (render.Fault is { } fault)
            {
                logger.LogWarning(
                    "Recording {Recording} has no picture: {Fault} ({ExitCode}). {Note}",
                    subject.Id.Wire,
                    fault,
                    render.ExitCode,
                    render.Note);

                await worklist.IllustrateAsync(subject.Id, ThumbnailState.Failed, fault, cancellationToken);

                return Worked.Settling(ThumbnailState.Failed);
            }

            await worklist.IllustrateAsync(subject.Id, ThumbnailState.Ready, null, cancellationToken);

            if (plan.OfSomethingUnfinished)
            {
                logger.LogInformation(
                    "Recording {Recording} is illustrated, and the ledger says the recording is unfinished.",
                    subject.Id.Wire);
            }

            return Worked.Settling(ThumbnailState.Ready);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception failure)
        {
            logger.LogError(
                failure,
                "Illustrating recording {Recording} threw, which leaves the recording itself untouched.",
                subject.Id.Wire);

            return Worked.LeftAsItWas;
        }
    }

    private async Task<ThumbnailRender?> RenderedAsync(
        ThumbnailSubject subject,
        string room,
        ThumbnailPlan plan,
        CancellationToken cancellationToken)
    {
        string held = Path.Combine(room, subject.FileName.Value);
        ThumbnailRender render = await renderer.RenderAsync(Request(subject, held, plan), cancellationToken);

        if (render.Fault is not ThumbnailFault.SourceOutOfReach)
        {
            return render;
        }

        RecordingSource found = await sources.FindAsync(subject.Root, subject.FileName, cancellationToken);

        if (found.Standing is RecordingSourceStanding.OutOfReach)
        {
            logger.LogInformation(
                "Recording {Recording} was not found under output root {Root}, and that root is not within reach of "
                + "this process, so the recording keeps its place in the queue and is not given up on.",
                subject.Id.Wire,
                subject.Root.Value);

            return null;
        }

        return found.File is { } moved && !string.Equals(moved.FullName, held, StringComparison.Ordinal)
            ? await renderer.RenderAsync(Request(subject, moved.FullName, plan), cancellationToken)
            : render;
    }

    private ThumbnailRequest Request(ThumbnailSubject subject, string source, ThumbnailPlan plan)
        => new(
            source,
            Path.Combine(settings.WrittenTo!, subject.Id.Wire + Extension),
            subject.Service,
            plan.At);

    private string? Mounted(OutputRoot root) => mounts.WhereIs(root);

    private readonly record struct Worked(ThumbnailState? Settled, OutputRoot? DiskFoundAway)
    {
        public static Worked LeftAsItWas => new(null, null);

        public static Worked Settling(ThumbnailState settled) => new(settled, null);

        public static Worked FindingAway(OutputRoot disk) => new(null, disk);
    }

    private sealed class PassTally
    {
        private readonly HashSet<RecordingId> taken = [];

        private readonly HashSet<OutputRoot> away = [];

        public int Read { get; private set; }

        public int Drawn { get; private set; }

        public int Skipped { get; private set; }

        public int Failed { get; private set; }

        public int DisksAway => away.Count;

        public IReadOnlyList<OutputRoot> StillWithinReach(IReadOnlyList<OutputRoot> roots)
            => [.. roots.Where(root => !away.Contains(root))];

        public bool IsStillToTake(ThumbnailSubject subject)
            => !taken.Contains(subject.Id) && !away.Contains(subject.Root);

        public void Count(RecordingId id, Worked worked)
        {
            taken.Add(id);

            if (worked.DiskFoundAway is { } disk)
            {
                away.Add(disk);

                return;
            }

            Read++;
            Drawn += worked.Settled is ThumbnailState.Ready ? 1 : 0;
            Skipped += worked.Settled is ThumbnailState.Skipped ? 1 : 0;
            Failed += worked.Settled is ThumbnailState.Failed ? 1 : 0;
        }
    }
}

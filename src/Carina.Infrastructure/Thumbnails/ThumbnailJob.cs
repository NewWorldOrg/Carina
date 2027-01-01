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

        return await WorkOnAsync(worklist, subject, cancellationToken) switch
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
        IReadOnlyList<OutputRoot> withinReach = sources.NotSetAside(known);
        IReadOnlyList<ThumbnailSubject> awaiting =
            await worklist.AwaitingAsync(withinReach, settings.AtMostAPass, cancellationToken);
        int outOfReach = await worklist.WaitingOutOfReachAsync(withinReach, cancellationToken);
        int nowhere = withinReach.Count == known.Count
            ? outOfReach
            : Math.Min(outOfReach, await worklist.WaitingOutOfReachAsync(known, cancellationToken));

        int drawn = 0;
        int skipped = 0;
        int failed = 0;

        foreach (ThumbnailSubject subject in awaiting)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (await WorkOnAsync(worklist, subject, cancellationToken))
            {
                case ThumbnailState.Ready:
                    drawn++;
                    break;
                case ThumbnailState.Skipped:
                    skipped++;
                    break;
                case ThumbnailState.Failed:
                    failed++;
                    break;
                default:
                    break;
            }
        }

        logger.Log(
            awaiting.Count == 0 && outOfReach == 0 ? LogLevel.Debug : LogLevel.Information,
            "A thumbnail pass read {Read} recording(s): {Drawn} drawn, {Skipped} skipped, {Failed} failed, "
            + "{OutOfReach} left unread under a root out of reach.",
            awaiting.Count,
            drawn,
            skipped,
            failed,
            outOfReach);

        return ThumbnailPass.Of(awaiting.Count, drawn, skipped, failed, outOfReach, outOfReach - nowhere);
    }

    private async Task<ThumbnailState?> WorkOnAsync(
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

    private async Task<ThumbnailState?> DrawAsync(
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

                return ThumbnailState.Skipped;
            }

            if (Mounted(subject.Root) is not { } source)
            {
                logger.LogWarning(
                    "Output root {Root} is named by the ledger and nothing tells this process where it is mounted, "
                    + "so recording {Recording} keeps its place in the queue.",
                    subject.Root.Value,
                    subject.Id.Wire);

                return null;
            }

            if (await RenderedAsync(subject, source, plan, cancellationToken) is not { } render)
            {
                return null;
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

                return ThumbnailState.Failed;
            }

            await worklist.IllustrateAsync(subject.Id, ThumbnailState.Ready, null, cancellationToken);

            if (plan.OfSomethingUnfinished)
            {
                logger.LogInformation(
                    "Recording {Recording} is illustrated, and the ledger says the recording is unfinished.",
                    subject.Id.Wire);
            }

            return ThumbnailState.Ready;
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

            return null;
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
            logger.LogWarning(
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
}

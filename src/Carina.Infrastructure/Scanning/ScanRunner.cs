using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

using Carina.Domain.Scans;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Scanning;

public abstract record ProposalClaim
{
    private ProposalClaim()
    {
    }

    public sealed record Claimed(ScanProposal Proposal, Guid Hold) : ProposalClaim;

    public sealed record AlreadyBeingApplied : ProposalClaim;

    public sealed record Gone : ProposalClaim;
}

public sealed record ScanProposal(
    ScanRunId ScanRunId,
    ScanDifference Difference,
    IReadOnlyList<TuneSystem> Systems);

public sealed record ScanLaunch
{
    private ScanLaunch(
        ScanRunId? started,
        ScanRunId? alreadyRunning,
        string? couldNotStart,
        bool noTunerReceivesIt = false)
    {
        Started = started;
        AlreadyRunning = alreadyRunning;
        CouldNotStartBecause = couldNotStart;
        NoTunerReceivesIt = noTunerReceivesIt;
    }

    public ScanRunId? Started { get; }

    public ScanRunId? AlreadyRunning { get; }

    public string? CouldNotStartBecause { get; }

    public bool NoTunerReceivesIt { get; }

    public bool WasStarted => Started is not null;

    public static ScanLaunch Of(ScanRunId started)
    {
        ArgumentNullException.ThrowIfNull(started);

        return new ScanLaunch(started, null, null);
    }

    public static ScanLaunch RefusedBecauseOneIsRunning(ScanRunId? alreadyRunning)
        => new(null, alreadyRunning, null);

    public static ScanLaunch CouldNotStart(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new ScanLaunch(null, null, reason);
    }

    public static ScanLaunch NothingATunerCanReceive(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new ScanLaunch(null, null, reason, noTunerReceivesIt: true);
    }
}

public sealed class ScanRunner(IServiceScopeFactory scopes, ILogger<ScanRunner> logger) : IHostedService
{
    public const int ProposalsKept = 8;

    public const string UnexpectedEnd = "the scan ended without concluding; the app log names the failure";

    private readonly ConcurrentDictionary<ScanRunId, CancellationTokenSource> live = [];
    private readonly ConcurrentDictionary<ScanRunId, ScanProposal> proposals = [];
    private readonly ConcurrentDictionary<ScanRunId, Guid> claimed = [];
    private readonly ConcurrentDictionary<Task, byte> walks = [];
    private readonly ConcurrentQueue<ScanRunId> order = new();

    private volatile bool stopping;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await AbandonWhatAnEarlierProcessLeftAsync(cancellationToken);
        }
        catch (Exception error)
        {
            logger.LogError(
                error,
                "A scan left behind by an earlier process could not be settled at startup.");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        stopping = true;

        foreach (ScanRunId id in live.Keys)
        {
            TryCancel(id);
        }

        Task[] pending = walks.Keys.ToArray();

        if (pending.Length == 0)
        {
            return;
        }

        try
        {
            await Task.WhenAll(pending).WaitAsync(cancellationToken);
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException)
        {
            logger.LogWarning(
                "The app stopped before {Count} scan walk(s) had finished settling.",
                pending.Length);
        }
    }

    public async Task<ScanLaunch> LaunchAsync(ScanScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var announced = new TaskCompletionSource<ScanRunId>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = new CancellationTokenSource();
        var announcement = new Announcement(this, announced, cancellation);
        Task<ScanOutcome> walking = Task.Run(
            () => WalkAsync(scope, announcement, cancellation),
            CancellationToken.None);

        walks[walking] = 0;
        _ = walking.ContinueWith(
            finished => walks.TryRemove(finished, out _),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        await Task.WhenAny(announced.Task, walking).WaitAsync(cancellationToken);

        if (announced.Task.IsCompletedSuccessfully)
        {
            return ScanLaunch.Of(announced.Task.Result);
        }

        ScanOutcome outcome = await walking;

        return outcome.CouldNotStartBecause switch
        {
            { } reason when outcome.NoTunerReceivesIt => ScanLaunch.NothingATunerCanReceive(reason),
            { } reason => ScanLaunch.CouldNotStart(reason),
            _ => ScanLaunch.RefusedBecauseOneIsRunning(outcome.AlreadyRunning),
        };
    }

    public bool IsWalking(ScanRunId id) => live.ContainsKey(id);

    public bool TryCancel(ScanRunId id)
    {
        if (!live.TryGetValue(id, out CancellationTokenSource? cancellation))
        {
            return false;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        return true;
    }

    public bool TryPeekProposal(ScanRunId id, [NotNullWhen(true)] out ScanProposal? proposal)
        => proposals.TryGetValue(id, out proposal);

    public ProposalClaim ClaimProposal(ScanRunId id)
    {
        Guid hold = Guid.NewGuid();

        if (!claimed.TryAdd(id, hold))
        {
            return new ProposalClaim.AlreadyBeingApplied();
        }

        if (proposals.TryGetValue(id, out ScanProposal? proposal))
        {
            return new ProposalClaim.Claimed(proposal, hold);
        }

        claimed.TryRemove(new KeyValuePair<ScanRunId, Guid>(id, hold));

        return new ProposalClaim.Gone();
    }

    public void ProposalApplied(ScanRunId id, Guid hold)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (!claimed.TryGetValue(id, out Guid held) || held != hold)
        {
            return;
        }

        proposals.TryRemove(id, out _);
        claimed.TryRemove(new KeyValuePair<ScanRunId, Guid>(id, hold));
    }

    public void GiveBackProposal(ScanRunId id, Guid hold)
    {
        ArgumentNullException.ThrowIfNull(id);

        claimed.TryRemove(new KeyValuePair<ScanRunId, Guid>(id, hold));
    }

    private async Task AbandonWhatAnEarlierProcessLeftAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scoped = scopes.CreateScope();

        IScanRunRepository runs = scoped.ServiceProvider.GetRequiredService<IScanRunRepository>();

        if (await runs.FindRunningAsync(cancellationToken) is not { } abandoned)
        {
            return;
        }

        ScanConclusion.Abandon(
            abandoned,
            scoped.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);

        await runs.SaveAsync(abandoned, cancellationToken);

        logger.LogWarning(
            "Scan {ScanRunId} was left running by an earlier process and was settled so that scanning is possible again.",
            abandoned.Id.Value);
    }

    private async Task<ScanOutcome> WalkAsync(
        ScanScope scope,
        Announcement announcement,
        CancellationTokenSource cancellation)
    {
        try
        {
            using IServiceScope scoped = scopes.CreateScope();

            try
            {
                ScanOutcome outcome = await scoped.ServiceProvider
                    .GetRequiredService<IChannelScanOrchestrator>()
                    .RunAsync(scope, announcement, cancellation.Token);

                Remember(outcome);

                return outcome;
            }
            catch (Exception error)
            {
                await SettleAsync(announcement.Run);

                if (announcement.Run is { } run)
                {
                    logger.LogError(error, "Scan {ScanRunId} ended without concluding.", run.Id.Value);
                }
                else
                {
                    logger.LogError(error, "A channel scan failed before it was started.");
                }

                return ScanOutcome.CouldNotStart(UnexpectedEnd);
            }
        }
        finally
        {
            if (announcement.Run is { } run)
            {
                live.TryRemove(run.Id, out _);
            }

            cancellation.Dispose();
        }
    }

    private async Task SettleAsync(ScanRun? started)
    {
        if (started is null)
        {
            return;
        }

        try
        {
            using IServiceScope scoped = scopes.CreateScope();

            IScanRunRepository runs = scoped.ServiceProvider.GetRequiredService<IScanRunRepository>();

            if (await runs.FindAsync(started.Id, CancellationToken.None) is not { IsRunning: true } stuck)
            {
                return;
            }

            stuck.Fail(
                UnexpectedEnd,
                scoped.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);

            await runs.SaveAsync(stuck, CancellationToken.None);
        }
        catch (Exception error)
        {
            logger.LogError(
                error,
                "A scan that ended without concluding could not be settled; scanning stays blocked until it is.");
        }
    }

    private void Remember(ScanOutcome outcome)
    {
        if (outcome.Run is not { ProposesADifference: true } run)
        {
            return;
        }

        proposals[run.Id] = new ScanProposal(
            run.Id,
            outcome.Difference,
            [.. outcome.Attempts.Select(attempt => attempt.Tuning.System).Distinct()]);
        order.Enqueue(run.Id);

        while (order.Count > ProposalsKept && order.TryDequeue(out ScanRunId? oldest))
        {
            proposals.TryRemove(oldest, out _);
        }
    }

    private sealed class Announcement(
        ScanRunner runner,
        TaskCompletionSource<ScanRunId> announced,
        CancellationTokenSource cancellation) : IScanRunObserver
    {
        public ScanRun? Run { get; private set; }

        public ScanStop Stop => runner.stopping
            ? ScanStop.BecauseTheAppIsStopping
            : ScanStop.AsRequested;

        public void Started(ScanRun run)
        {
            Run = run;
            runner.live[run.Id] = cancellation;
            announced.TrySetResult(run.Id);
        }
    }
}

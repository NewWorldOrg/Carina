using Carina.Api.Common;
using Carina.Domain.Scans;
using Carina.Infrastructure.Scanning;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Services;

public enum ScanFailure
{
    NoSuchRun = 1,

    StillRunning = 2,

    NeverCompleted = 3,

    ProposalGone = 4,

    NotWalkingHere = 5,

    AlreadyEnded = 6,

    ApplyInFlight = 7,
}

public sealed record ScanProgress(
    ScanRun Run,
    IReadOnlyList<ScanRunAttempt> Attempts,
    ScanDifference? Difference);

public sealed class ScanService(
    ScanRunner runner,
    IScanRunRepository runs,
    ScanApplier applier,
    ILogger<ScanService> logger)
{
    public const int RecentRuns = 20;

    public async Task<ServiceResult<ScanLaunch>> StartAsync(
        ScanScope scope,
        CancellationToken cancellationToken)
        => ServiceResult<ScanLaunch>.Success(await runner.LaunchAsync(scope, cancellationToken));

    public async Task<ServiceResult<ScanProgress, ScanFailure>> ProgressAsync(
        ScanRunId id,
        CancellationToken cancellationToken)
    {
        if (await runs.FindAsync(id, cancellationToken) is not { } run)
        {
            return Missing<ScanProgress>(id);
        }

        return ServiceResult<ScanProgress, ScanFailure>.Success(
            await ProgressOfAsync(run, cancellationToken));
    }

    public async Task<ServiceResult<ScanProgress, ScanFailure>> CancelAsync(
        ScanRunId id,
        CancellationToken cancellationToken)
    {
        if (await runs.FindAsync(id, cancellationToken) is not { } run)
        {
            return Missing<ScanProgress>(id);
        }

        if (!runner.TryCancel(id))
        {
            return ServiceResult<ScanProgress, ScanFailure>.Failure(
                run.IsRunning
                    ? "This scan is not being walked by this process, so there is nothing here to stop."
                    : $"This scan already ended as {run.State}.",
                run.IsRunning ? ScanFailure.NotWalkingHere : ScanFailure.AlreadyEnded);
        }

        return ServiceResult<ScanProgress, ScanFailure>.Success(
            await ProgressOfAsync(run, cancellationToken));
    }

    public async Task<ServiceResult<ScanApplication, ScanFailure>> ApplyAsync(
        ScanRunId id,
        CancellationToken cancellationToken)
    {
        if (await runs.FindAsync(id, cancellationToken) is not { } run)
        {
            return Missing<ScanApplication>(id);
        }

        if (run.RefusalToApply() is { } refusal)
        {
            return refusal is ScanApplyRefusal.StillRunning
                ? ServiceResult<ScanApplication, ScanFailure>.Failure(
                    "This scan is still walking; its difference is not settled yet.",
                    ScanFailure.StillRunning)
                : ServiceResult<ScanApplication, ScanFailure>.Failure(
                    $"A scan that ended as {run.State} writes nothing; only a completed one can be applied.",
                    ScanFailure.NeverCompleted);
        }

        ProposalClaim claim = runner.ClaimProposal(id);

        if (claim is not ProposalClaim.Claimed(var proposal, var hold))
        {
            return claim is ProposalClaim.AlreadyBeingApplied
                ? ServiceResult<ScanApplication, ScanFailure>.Failure(
                    "This scan's difference is being applied; ask again once that has finished.",
                    ScanFailure.ApplyInFlight)
                : ServiceResult<ScanApplication, ScanFailure>.Failure(
                    "The difference this scan proposed is no longer held; scan again to propose a fresh one.",
                    ScanFailure.ProposalGone);
        }

        bool written = false;

        try
        {
            ScanApplication applied = await applier.ApplyAsync(
                proposal.Difference,
                proposal.Systems,
                cancellationToken);

            runner.ProposalApplied(id, hold);
            written = true;
            logger.LogInformation(
                "The difference of scan {ScanRunId} was applied: {ServicesAdded} service(s) added, {ServicesRemoved} removed, "
                + "{ChannelsAdded} channel(s) added, {ChannelsRemoved} removed.",
                id.Value,
                applied.ServicesAdded,
                applied.ServicesRemoved,
                applied.ChannelsAdded,
                applied.ChannelsRemoved);

            return ServiceResult<ScanApplication, ScanFailure>.Success(applied);
        }
        finally
        {
            if (!written)
            {
                runner.GiveBackProposal(id, hold);
            }
        }
    }

    public async Task<ServiceResult<IReadOnlyList<ScanRun>>> ListAsync(CancellationToken cancellationToken)
        => ServiceResult<IReadOnlyList<ScanRun>>.Success(
            await runs.ListRecentAsync(RecentRuns, cancellationToken));

    private static ServiceResult<T, ScanFailure> Missing<T>(ScanRunId id)
        => ServiceResult<T, ScanFailure>.Failure(
            $"No scan called '{id.Value}' was ever started here.",
            ScanFailure.NoSuchRun);

    private async Task<ScanProgress> ProgressOfAsync(ScanRun run, CancellationToken cancellationToken)
        => new(
            run,
            await runs.ListAttemptsAsync(run.Id, cancellationToken),
            runner.TryPeekProposal(run.Id, out ScanProposal? proposal) ? proposal.Difference : null);
}

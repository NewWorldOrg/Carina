using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Integrity;

public sealed class IntegrityCheckJob(
    IServiceScopeFactory scopes,
    IRecordingFileSurvey survey,
    IWrittenFileSurvey written,
    IOutputRootMounts mounts,
    IntegritySettings settings,
    TimeProvider clock,
    ILogger<IntegrityCheckJob> logger) : BackgroundService, IIntegrityCheckWatch
{
    private readonly JobRounds rounds = new(logger, clock, "A ledger check");

    private readonly Lock gate = new();

    private IntegrityCheckId? running;

    private bool toldNothingToWalk;

    public IntegrityCheckId? RunningCheck
    {
        get
        {
            lock (gate)
            {
                return running;
            }
        }
    }

    public bool IsRunning => RunningCheck is not null;

    public async Task<IntegrityRun> RunAsync(CancellationToken cancellationToken)
    {
        IntegrityCheckId asked = IntegrityCheckId.New();

        lock (gate)
        {
            if (running is { } walking)
            {
                return IntegrityRun.RefusedBecauseOneIsRunning(walking);
            }

            running = asked;
        }

        try
        {
            return IntegrityRun.Of(await SweepAsync(asked, cancellationToken));
        }
        finally
        {
            lock (gate)
            {
                running = null;
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstSweep;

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

            waiting = settings.BetweenSweeps;

            if (NothingToWalk())
            {
                continue;
            }

            if (await rounds.RunAsync(() => RunAsync(stoppingToken), stoppingToken) is RoundEnd.Stopped)
            {
                break;
            }
        }
    }

    private bool NothingToWalk()
    {
        bool nothing = mounts.All().Count is 0;

        if (nothing && !toldNothingToWalk)
        {
            logger.LogWarning(
                "No output root is mounted into this process and no disk has been found, so the ledger is not "
                + "checked against the files until one is.");
        }

        toldNothingToWalk = nothing;

        return nothing;
    }

    private async Task<IntegrityReport> SweepAsync(IntegrityCheckId id, CancellationToken cancellationToken)
    {
        DateTime startedAt = clock.GetUtcNow().UtcDateTime;

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IntegrityClaims claims = await scope.ServiceProvider
            .GetRequiredService<IntegrityClaimDomainService>()
            .ReadAsync(cancellationToken);
        IReadOnlyList<LedgerFile> ledger = claims.Ledger;

        IReadOnlyList<OutputRoot> roots = await survey.RootsAsync(cancellationToken);
        List<RootListing> listings = [];

        IReadOnlyList<OutputRoot> recordingRoots = Walked(roots, ledger);

        foreach (OutputRoot root in recordingRoots)
        {
            listings.Add(await survey.ListAsync(root, cancellationToken));
        }

        foreach (OutputRoot place in written.Places.Where(place => !recordingRoots.Contains(place)))
        {
            listings.Add(await written.ListAsync(place, cancellationToken));
        }

        IntegrityReport swept = IntegrityScan.Compare(
            id,
            ledger,
            written.Claimed(ledger, claims.Declared),
            listings,
            startedAt,
            clock.GetUtcNow().UtcDateTime,
            written.Drawn(ledger));

        await scope.ServiceProvider
            .GetRequiredService<IIntegrityCheckRepository>()
            .SaveAsync(swept, cancellationToken);

        logger.LogInformation(
            "A ledger check read {Rows} row(s) and {Files} file(s) across {Roots} place(s) "
            + "and found {Findings} disagreement(s).",
            swept.Check.LedgerRowsRead,
            swept.Check.FilesRead,
            swept.Check.RootsWalked,
            swept.Findings.Count);

        return swept;
    }

    private static IReadOnlyList<OutputRoot> Walked(
        IReadOnlyList<OutputRoot> offered,
        IReadOnlyList<LedgerFile> ledger)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<OutputRoot> walked = [];

        foreach (OutputRoot root in offered.Concat(ledger.Select(row => row.Root)))
        {
            if (seen.Add(root.Value))
            {
                walked.Add(root);
            }
        }

        return walked;
    }
}

using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Hosting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public sealed record CatalogMatchingLook(SpareTimeVerdict? Verdict, CatalogMatched? Matched, bool Marked, CatalogEntry? Reestimated = null);

public sealed class CatalogMatchingJob(
    IServiceScopeFactory scopes,
    LearningRecords records,
    FollowedToTheEnd followed,
    MatchedAtOnce matchedAtOnce,
    CatalogMatchingSettings settings,
    TroublesToldLately lately,
    TimeProvider clock,
    ILogger<CatalogMatchingJob> logger) : BackgroundService
{
    private readonly JobRounds rounds = new(logger, clock, "A matching against the catalog");

    private const string Unmatched = "catalog:unmatched";

    private const string Unestimated = "catalog:unestimated";

    public async Task<CatalogMatchingLook> MatchFollowedAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;

        if (await records.FindAsync(id, cancellationToken) is not { IsMatchedAtOnce: true } record)
        {
            return new CatalogMatchingLook(null, null, false);
        }

        CatalogMatchingLook look = await MatchItsOwnAsync(services, record, null, cancellationToken);

        if (look.Marked)
        {
            matchedAtOnce.Tell(id);
        }

        return look;
    }

    public async Task<CatalogMatchingLook> LookAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        DateTime now = Now();
        SpareTimeVerdict verdict = SpareTime.Judge(await services.GetRequiredService<IOccupancyReader>().ReadAsync(now, cancellationToken), now);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return new CatalogMatchingLook(verdict, null, false);
        }

        if (await services.GetRequiredService<ICatalogWorklist>().NextAsync(now, cancellationToken) is { } next)
        {
            return await MatchItsOwnAsync(services, next, verdict, cancellationToken);
        }

        return await services.GetRequiredService<ICatalogRepository>().NextToReestimateAsync(now, cancellationToken) is { } outdated
            ? await ReestimateItsOwnAsync(services, outdated, verdict, cancellationToken)
            : new CatalogMatchingLook(verdict, null, false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan waiting = settings.BeforeFirstLook;

        while (await WaitAsync(waiting, stoppingToken))
        {
            if (followed.TryTake(out RecordingId? id))
            {
                await OnceAsync(token => MatchFollowedAsync(id, token), stoppingToken);

                continue;
            }

            CatalogMatchingLook? look = await OnceAsync(LookAsync, stoppingToken);

            waiting = look?.Matched is null && look?.Reestimated is null ? settings.BetweenLooks : settings.AfterAMatch;
        }
    }

    private async Task<CatalogMatchingLook> MatchItsOwnAsync(
        IServiceProvider services,
        LearningExtraction record,
        SpareTimeVerdict? verdict,
        CancellationToken cancellationToken)
    {
        try
        {
            CatalogMatchingLook look = await MatchAsync(services, record, verdict, cancellationToken);

            lately.Cleared(Unmatched, record.RecordingId.Value);

            return look;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            await SetAsideAsync(record, failure, cancellationToken);

            return new CatalogMatchingLook(verdict, null, false);
        }
    }

    private async Task SetAsideAsync(LearningExtraction record, Exception failure, CancellationToken cancellationToken)
    {
        DateTime now = Now();
        LearningExtraction? setAside = null;
        ExtractionChange? change = null;

        try
        {
            change = await records.ChangeAsync(
                record.RecordingId,
                found =>
                {
                    setAside = found;

                    return found.MatchingFailed(record.UpdatedAt, now);
                },
                cancellationToken);
        }
        finally
        {
            Told(record.RecordingId, failure, change, setAside);
        }
    }

    private void Told(RecordingId recording, Exception failure, ExtractionChange? change, LearningExtraction? setAside)
    {
        if (change is ExtractionChange.Written && setAside is { MatchingGivenUp: true })
        {
            lately.Cleared(Unmatched, recording.Value);
            logger.LogWarning(
                failure,
                "Recording {Recording} could not be matched against the catalog after {Failures} failures in a row, and it is not tried "
                + "again: it is given up, and stays without a detection until its data is read again.",
                recording.Wire,
                setAside.MatchingFailures);

            return;
        }

        if (change is ExtractionChange.Written && setAside is not null)
        {
            logger.Log(
                LevelOf(Unmatched, recording.Value, failure, LogLevel.Warning),
                failure,
                "Recording {Recording} could not be matched against the catalog ({Failures} failure(s) in a row); it is set aside "
                + "until {RetryAt:O}, and the recordings behind it are matched meanwhile.",
                recording.Wire,
                setAside.MatchingFailures,
                setAside.MatchingRetryAt);

            return;
        }

        if (change is null)
        {
            logger.Log(
                LevelOf(Unmatched, recording.Value, failure, LogLevel.Error),
                failure,
                "Recording {Recording} could not be matched against the catalog, and the failure could not be written to its "
                + "record; it stays first in line and is tried again at the next look.",
                recording.Wire);

            return;
        }

        logger.Log(
            LevelOf(Unmatched, recording.Value, failure, LogLevel.Warning),
            failure,
            "Recording {Recording} could not be matched against the catalog, and its record changed meanwhile ({Change}); no failure "
            + "is counted against it, and it is matched as it now stands.",
            recording.Wire,
            change);
    }

    private LogLevel LevelOf(string trouble, Guid subject, Exception failure, LogLevel news)
        => lately.IsNews(trouble, subject, failure.GetType().Name) ? news : LogLevel.Debug;

    private async Task<CatalogMatchingLook> MatchAsync(
        IServiceProvider services,
        LearningExtraction record,
        SpareTimeVerdict? verdict,
        CancellationToken cancellationToken)
    {
        CatalogMatched matched = await services.GetRequiredService<CatalogMatching>().MatchAsync(record, settings.Around, Now(), cancellationToken);
        ICatalogRepository catalog = services.GetRequiredService<ICatalogRepository>();

        await catalog.KeepAsync(matched.Change, cancellationToken);
        await HeardAnewAsync(services, matched.Change, cancellationToken);
        await DetectAnewAsync(await services.GetRequiredService<CatalogMatchingDomainService>().LookingAtAsync(record, cancellationToken), cancellationToken);

        ExtractionChange marked = await records.ChangeAsync(record.RecordingId, found => found.MatchedAsRead(record.UpdatedAt, Now()), cancellationToken);

        return new CatalogMatchingLook(verdict, matched, marked is ExtractionChange.Written);
    }

    private async Task<CatalogMatchingLook> ReestimateItsOwnAsync(
        IServiceProvider services,
        CatalogEntry entry,
        SpareTimeVerdict verdict,
        CancellationToken cancellationToken)
    {
        CatalogEntryAsRead asRead = entry.AsRead();

        try
        {
            CatalogMatchingLook look = await ReestimateAsync(services, entry, verdict, cancellationToken);

            lately.Cleared(Unestimated, entry.Id.Value);

            return look;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            await SetAsideAsync(entry.Id, asRead, failure, cancellationToken);

            return new CatalogMatchingLook(verdict, null, false);
        }
    }

    private async Task SetAsideAsync(CatalogEntryId entry, CatalogEntryAsRead asRead, Exception failure, CancellationToken cancellationToken)
    {
        EntrySetAside? kept = null;

        try
        {
            kept = await SetAsideInTheCatalogAsync(entry, asRead, cancellationToken);
        }
        finally
        {
            Told(entry, failure, kept);
        }
    }

    private async Task<EntrySetAside> SetAsideInTheCatalogAsync(CatalogEntryId id, CatalogEntryAsRead asRead, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        ICatalogRepository catalog = scope.ServiceProvider.GetRequiredService<ICatalogRepository>();
        IReadOnlyList<CatalogEntry> found = await catalog.EntriesAsync([id], cancellationToken);

        if (found.Count is 0 || !found[0].ReestimationFailed(asRead, Now()))
        {
            return new EntrySetAside(null);
        }

        await catalog.SaveAsync(found[0], cancellationToken);

        return new EntrySetAside(found[0]);
    }

    private void Told(CatalogEntryId entry, Exception failure, EntrySetAside? kept)
    {
        if (kept?.Entry is { ReestimationGivenUp: true } givenUp)
        {
            lately.Cleared(Unestimated, entry.Value);
            logger.LogWarning(
                failure,
                "Catalog entry {Entry} could not be estimated again after {Failures} failures in a row, and it is not tried again: "
                + "it is given up, and keeps the kind it has until a recording hears it again, a change of links puts it back, "
                + "or the estimation moves on to a new version.",
                entry.Value,
                givenUp.ReestimationFailures);

            return;
        }

        if (kept?.Entry is { } setAside)
        {
            logger.Log(
                LevelOf(Unestimated, entry.Value, failure, LogLevel.Warning),
                failure,
                "Catalog entry {Entry} could not be estimated again ({Failures} failure(s) in a row); it is set aside until "
                + "{RetryAt:O}, and the other entries waiting are estimated meanwhile.",
                entry.Value,
                setAside.ReestimationFailures,
                setAside.ReestimationRetryAt);

            return;
        }

        if (kept is null)
        {
            logger.Log(
                LevelOf(Unestimated, entry.Value, failure, LogLevel.Error),
                failure,
                "Catalog entry {Entry} could not be estimated again, and the failure could not be written to it; it stays first in "
                + "line and is tried again at the next look.",
                entry.Value);

            return;
        }

        logger.Log(
            LevelOf(Unestimated, entry.Value, failure, LogLevel.Warning),
            failure,
            "Catalog entry {Entry} could not be estimated again, and it changed meanwhile, estimated, removed or put back to wait "
            + "by a change of links; no failure is counted against it, and it is estimated as it now stands.",
            entry.Value);
    }

    private sealed record EntrySetAside(CatalogEntry? Entry);

    private async Task<CatalogMatchingLook> ReestimateAsync(
        IServiceProvider services,
        CatalogEntry entry,
        SpareTimeVerdict verdict,
        CancellationToken cancellationToken)
    {
        CatalogChange change = await services.GetRequiredService<CatalogMatching>().ReestimateAsync(entry, Now(), cancellationToken);
        ICatalogRepository catalog = services.GetRequiredService<ICatalogRepository>();

        await catalog.KeepAsync(change, cancellationToken);
        await HeardAnewAsync(services, change, cancellationToken);

        return new CatalogMatchingLook(verdict, null, false, entry);
    }

    private async Task HeardAnewAsync(IServiceProvider services, CatalogChange change, CancellationToken cancellationToken)
        => await DetectAnewAsync(await services.GetRequiredService<CatalogMatchingDomainService>().HeardAnewAsync(change, cancellationToken), cancellationToken);

    private async Task DetectAnewAsync(IReadOnlyList<RecordingId> recordings, CancellationToken cancellationToken)
    {
        DateTime now = Now();

        foreach (RecordingId recording in recordings)
        {
            await records.ChangeAsync(recording, record => record.CatalogChanged(now), cancellationToken);
        }
    }

    private async Task<CatalogMatchingLook?> OnceAsync(Func<CancellationToken, Task<CatalogMatchingLook>> matching, CancellationToken stoppingToken)
    {
        CatalogMatchingLook? look = null;

        await rounds.RunAsync(
            async () =>
            {
                CatalogMatchingLook looked = await matching(stoppingToken);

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
        Task told = followed.WaitAsync(either.Token);

        await Task.WhenAny(elapsed, told);
        await either.CancelAsync();
        await Task.WhenAll(elapsed, told).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        return !stoppingToken.IsCancellationRequested;
    }

    private void Told(CatalogMatchingLook look)
    {
        if (look.Reestimated is { } entry)
        {
            logger.LogInformation(
                "Catalog entry {Entry} was estimated again with version {Version} of the estimation, as {Kind}.",
                entry.Id.Value,
                entry.KindsVersion,
                entry.Kind);

            return;
        }

        if (look.Matched is not { } matched)
        {
            return;
        }

        logger.LogInformation(
            "Recording {Recording} was matched against the catalog {Path}: {Matches} match(es), {Started} entr(ies) started, "
            + "{Reestimated} estimated again and {Found} stretch(es) found; its record was {Marked}.",
            matched.Recording.Wire,
            look.Verdict is null ? "as soon as it was read to its end" : "in spare time",
            matched.Matches,
            matched.Change.Started.Count,
            matched.Change.Reestimated.Count,
            matched.Change.Found.Count,
            look.Marked ? "marked as matched" : "left waiting, having changed meanwhile");
    }
}

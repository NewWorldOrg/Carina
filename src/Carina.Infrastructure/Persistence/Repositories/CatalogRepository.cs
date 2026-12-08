using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class CatalogRepository(CarinaDbContext context) : ICatalogRepository
{
    public async Task<IReadOnlyList<CatalogEntry>> ListEntriesAsync(CancellationToken cancellationToken)
        => await context.Set<CatalogEntry>()
            .AsNoTracking()
            .OrderBy(entry => entry.FirstSeenAt)
            .ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CatalogEntry>> EntriesAsync(
        IReadOnlyCollection<CatalogEntryId> entries,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);

        CatalogEntryId[] named = [.. entries];

        return await context.Set<CatalogEntry>()
            .Where(entry => named.Contains(entry.Id))
            .OrderBy(entry => entry.FirstSeenAt)
            .ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CatalogOccurrence>> OccurrencesOfAsync(
        IReadOnlyCollection<CatalogEntryId> entries,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);

        CatalogEntryId[] named = [.. entries];

        return await context.Set<CatalogOccurrence>()
            .AsNoTracking()
            .Where(occurrence => named.Contains(occurrence.EntryId))
            .OrderBy(occurrence => occurrence.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CatalogOccurrence>> OccurrencesInAsync(
        IReadOnlyCollection<RecordingId> recordings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        RecordingId[] named = [.. recordings];

        return await context.Set<CatalogOccurrence>()
            .AsNoTracking()
            .Where(occurrence => named.Contains(occurrence.RecordingId))
            .OrderBy(occurrence => occurrence.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<CatalogSurroundings> SurroundingsAsync(
        IReadOnlyCollection<RecordingId> recordings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        RecordingId[] named = [.. recordings];
        List<HeardBeside> heard = await (
                from occurrence in context.Set<CatalogOccurrence>().AsNoTracking()
                join entry in context.Set<CatalogEntry>().AsNoTracking() on occurrence.EntryId equals entry.Id
                where named.Contains(occurrence.RecordingId)
                orderby occurrence.Id
                select new HeardBeside(
                    occurrence.EntryId,
                    occurrence.RecordingId,
                    occurrence.StartsAt,
                    occurrence.EndsAt,
                    occurrence.KindOverride,
                    entry.Kind,
                    entry.Confidence,
                    entry.DecidedBy,
                    entry.SeriesCount))
            .ToListAsync(cancellationToken);

        return new CatalogSurroundings(
        [
            .. heard.Select(stretch => ThemeStretch.Of(
                stretch.Entry,
                stretch.Recording,
                new SoundSpan(stretch.StartsAt, stretch.EndsAt),
                new CatalogEstimate(stretch.Kind, stretch.Confidence, stretch.DecidedBy),
                stretch.SeriesCount,
                stretch.KindOverride)),
        ]);
    }

    public async Task<IReadOnlyList<IReadOnlyList<RecordingId>>> SoundSharersAsync(CancellationToken cancellationToken)
    {
        CatalogKind[] linking = [CatalogKind.Opening, CatalogKind.Ending, CatalogKind.ProgrammeFixture];
        var heard = await (
                from occurrence in context.Set<CatalogOccurrence>().AsNoTracking()
                join entry in context.Set<CatalogEntry>().AsNoTracking() on occurrence.EntryId equals entry.Id
                where linking.Contains(entry.Kind)
                orderby occurrence.Id
                select new { entry.Kind, entry.Length, Occurrence = occurrence })
            .ToListAsync(cancellationToken);

        return
        [
            .. heard
                .Where(pair => CatalogKinds.LinksSeries(pair.Kind, pair.Length, pair.Occurrence))
                .GroupBy(pair => pair.Occurrence.EntryId)
                .Select(group => (IReadOnlyList<RecordingId>)[.. group.Select(pair => pair.Occurrence.RecordingId).Distinct()]),
        ];
    }

    public async Task<CatalogEntry?> NextToReestimateAsync(DateTime at, CancellationToken cancellationToken)
        => await context.Set<CatalogEntry>()
            .Where(entry => entry.KindsVersion < CatalogKinds.Version
                            && (entry.ReestimationFailedVersion != CatalogKinds.Version || entry.ReestimationRetryAt <= at))
            .OrderBy(entry => entry.FirstSeenAt)
            .ThenBy(entry => entry.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task SaveAsync(CatalogEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        context.Update(entry);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task KeepAsync(CatalogChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        context.AddRange(change.Started);
        context.AddRange(change.Found);
        context.UpdateRange(change.Reestimated);
        context.UpdateRange(change.Overridden);

        while (!await TryKeepAsync(change, cancellationToken))
        {
        }
    }

    private async Task<bool> TryKeepAsync(CatalogChange change, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException conflict) when (conflict.Entries.Any(entry => entry.Entity is CatalogEntry))
        {
            await transaction.RollbackAsync(cancellationToken);
            SetAside([.. conflict.Entries.Select(entry => entry.Entity).OfType<CatalogEntry>()], change);

            return false;
        }

        if (change.Relinking.Count > 0)
        {
            Guid[] relinking = [.. change.Relinking.Select(entry => entry.Value)];

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE segment_catalog_entry
                SET kinds_version = {CatalogKinds.Unsettled},
                    reestimation_failures = 0,
                    reestimation_failed_at = NULL,
                    reestimation_retry_at = NULL,
                    reestimation_failed_version = NULL
                WHERE NOT (id = ANY ({relinking}))
                  AND id IN (
                      SELECT heard.entry_id
                      FROM segment_catalog_occurrence heard
                      JOIN segment_catalog_occurrence linking ON linking.recording_id = heard.recording_id
                      WHERE linking.entry_id = ANY ({relinking}))
                """,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return true;
    }

    private sealed record HeardBeside(
        CatalogEntryId Entry,
        RecordingId Recording,
        TimeSpan StartsAt,
        TimeSpan EndsAt,
        SegmentKind? KindOverride,
        CatalogKind Kind,
        double? Confidence,
        CatalogDecision? DecidedBy,
        int SeriesCount);

    private void SetAside(CatalogEntry[] stale, CatalogChange change)
    {
        HashSet<CatalogEntryId> ids = [.. stale.Select(entry => entry.Id)];

        foreach (object kept in stale.Concat<object>(change.Overridden.Where(occurrence => ids.Contains(occurrence.EntryId))))
        {
            context.Entry(kept).State = EntityState.Detached;
        }
    }
}

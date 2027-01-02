using Carina.Domain.Base;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence.Configurations;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

using Npgsql;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodeJobRepository(CarinaDbContext context) : IEncodeJobRepository
{
    public async Task<EncodeJob?> FindAsync(EncodeJobId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return await context.Set<EncodeJob>().SingleOrDefaultAsync(job => job.Id == id, cancellationToken);
    }

    public async Task AddAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        context.Add(job);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);

        context.Update(job);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.Entry(job).State = EntityState.Detached;

            throw new EncodeJobMovedMeanwhileException(job.Id);
        }
    }

    public async Task<bool> WriteTheEndingAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (!job.HasEnded)
        {
            throw new InvalidOperationException($"Only a job that has ended has an ending to write, and this one stands at {job.Status}.");
        }

        HeldRow? held = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(row => row.Id == job.Id)
            .Select(row => new HeldRow(row.Status, row.Attempt, EF.Property<uint>(row, EncodeJobConfiguration.ConcurrencyToken)))
            .SingleOrDefaultAsync(cancellationToken);

        if (held is null || held.Status is not EncodeJobStatus.Running || held.Attempt != job.Attempt)
        {
            return false;
        }

        EntityEntry<EncodeJob> entry = context.Update(job);
        entry.Property<uint>(EncodeJobConfiguration.ConcurrencyToken).OriginalValue = held.Version;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            entry.State = EntityState.Detached;

            return false;
        }

        return true;
    }

    public async Task<PaginatedList<EncodeJob>> ListAsync(EncodeJobQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        IQueryable<EncodeJob> asked = context.Set<EncodeJob>().AsNoTracking();

        if (query.Statuses.Count > 0)
        {
            asked = asked.Where(row => query.Statuses.Contains(row.Status));
        }

        if (query.Recording is { } recording)
        {
            asked = asked.Where(row => row.RecordingId == recording);
        }

        int total = await asked.CountAsync(cancellationToken);
        List<EncodeJob> page = await asked
            .OrderByDescending(row => row.QueuedAt)
            .ThenByDescending(row => row.Id)
            .Skip((query.Page - 1) * query.PerPage)
            .Take(query.PerPage)
            .ToListAsync(cancellationToken);

        return new PaginatedList<EncodeJob>(page, total, query.Page, query.PerPage);
    }

    public async Task<IReadOnlyList<EncodeJob>> ListForRecordingAsync(RecordingId recordingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordingId);

        return await context.Set<EncodeJob>()
            .Where(row => row.RecordingId == recordingId)
            .OrderBy(row => row.QueuedAt)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<EncodeClaim> ClaimNextAsync(
        DateTime at,
        IReadOnlyCollection<OutputRoot> sourcesWithinReach,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourcesWithinReach);

        if (at.Kind is not DateTimeKind.Utc)
        {
            throw new ArgumentException("A claim is timed in UTC.", nameof(at));
        }

        DateTime when = at;

        OutputRoot[] reachable = [.. sourcesWithinReach];
        IQueryable<EncodeJob> waiting = context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(row => row.Status == EncodeJobStatus.Queued);

        EncodeJobId? next = await waiting
            .Where(row => !context.Set<Recording>()
                .Any(recording => recording.Id == row.RecordingId && !reachable.Contains(recording.OutputRoot)))
            .OrderBy(row => row.QueuedAt)
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (next is null)
        {
            return await waiting.AnyAsync(cancellationToken)
                ? EncodeClaim.SourcesOutOfReach()
                : EncodeClaim.NothingWaiting();
        }

        int written;

        try
        {
            written = await context.Set<EncodeJob>()
                .Where(row => row.Id == next && row.Status == EncodeJobStatus.Queued)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Status, EncodeJobStatus.Running)
                        .SetProperty(row => row.StartedAt, (DateTime?)when),
                    cancellationToken);
        }
        catch (DbUpdateException taken) when (IsAnotherRunning(taken))
        {
            return EncodeClaim.AnotherIsRunning();
        }
        catch (PostgresException taken) when (IsAnotherRunning(taken))
        {
            return EncodeClaim.AnotherIsRunning();
        }

        if (written is 0)
        {
            return EncodeClaim.TakenMeanwhile();
        }

        if (context.Set<EncodeJob>().Local.FindEntry(next) is { } stale)
        {
            stale.State = EntityState.Detached;
        }

        return EncodeClaim.Of(await context.Set<EncodeJob>().SingleAsync(row => row.Id == next, cancellationToken));
    }

    public async Task<IReadOnlyList<EncodeJob>> ListRunningAsync(CancellationToken cancellationToken)
        => await context.Set<EncodeJob>()
            .Where(row => row.Status == EncodeJobStatus.Running)
            .OrderBy(row => row.StartedAt)
            .ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);

    public async Task<ArtefactClaim> ClaimArtefactAsync(
        EncodeJob job,
        EncodeFileName name,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(name);

        int written;

        try
        {
            written = await context.Set<EncodeJob>()
                .Where(row => row.Id == job.Id && row.Status == EncodeJobStatus.Running)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.ArtefactName, name), cancellationToken);
        }
        catch (DbUpdateException taken) when (IsAnotherJobsArtefact(taken))
        {
            return ArtefactClaim.TakenByAnother;
        }
        catch (PostgresException taken) when (IsAnotherJobsArtefact(taken))
        {
            return ArtefactClaim.TakenByAnother;
        }

        if (written is 0)
        {
            throw new InvalidOperationException(
                "Only a job the ledger holds as running names its artefact, and the ledger holds no such row for this one.");
        }

        job.Name(name);
        await CatchUpWithTheRowAsync(job, cancellationToken);

        return ArtefactClaim.Claimed;
    }

    public async Task<int> TakeTheNameOverAsync(
        EncodeJob job,
        EncodeFileName name,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(name);

        if (!job.MakesItAgain)
        {
            throw new InvalidOperationException(
                "Only a job a person asked to make the artefact again takes the name over from an earlier one.");
        }

        if (at.Kind is not DateTimeKind.Utc)
        {
            throw new ArgumentException("A name is given up at a time in UTC.", nameof(at));
        }

        DateTime when = at;
        EncodeJobId self = job.Id;
        OutputRoot root = job.OutputRoot;

        return await context.Set<EncodeJob>()
            .Where(row => row.Id != self
                && row.OutputRoot == root
                && row.ArtefactName == name
                && row.NameGivenUpAt == null)
            .ExecuteUpdateAsync(
                update => update.SetProperty(row => row.NameGivenUpAt, (DateTime?)when),
                cancellationToken);
    }

    public async Task<IReadOnlyList<RecordingId>> ListRecordingsMadeMoreThanOnceAsync(CancellationToken cancellationToken)
        => await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(row => row.Status == EncodeJobStatus.Completed)
            .GroupBy(row => row.RecordingId)
            .Where(made => made.Count() > 1)
            .Select(made => made.Key)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RecordingId>> ListRecordingsWithUnfinishedJobsAsync(
        IReadOnlyCollection<RecordingId> recordings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        RecordingId[] asked = [.. recordings.Distinct()];

        if (asked.Length is 0)
        {
            return [];
        }

        return await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(row => asked.Contains(row.RecordingId) && !EncodeStandings.Terminal.Contains(row.Status))
            .Select(row => row.RecordingId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EncodeSpell>> RecentSpellsAsync(int most, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(most, 1);

        var finished = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(row => row.Status == EncodeJobStatus.Completed && row.StartedAt != null && row.EndedAt != null)
            .OrderByDescending(row => row.EndedAt)
            .ThenByDescending(row => row.Id)
            .Take(most)
            .Select(row => new { Started = row.StartedAt!.Value, Ended = row.EndedAt!.Value })
            .ToListAsync(cancellationToken);

        return [.. finished.Select(row => new EncodeSpell(row.Ended, row.Ended - row.Started))];
    }

    private async Task CatchUpWithTheRowAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        EntityEntry<EncodeJob> entry = context.Entry(job);

        if (entry.State is EntityState.Detached)
        {
            return;
        }

        uint version = await context.Set<EncodeJob>()
            .AsNoTracking()
            .Where(row => row.Id == job.Id)
            .Select(row => EF.Property<uint>(row, EncodeJobConfiguration.ConcurrencyToken))
            .SingleAsync(cancellationToken);

        PropertyEntry<EncodeJob, uint> token = entry.Property<uint>(EncodeJobConfiguration.ConcurrencyToken);
        token.OriginalValue = version;
        token.CurrentValue = version;
    }

    private static bool IsAnotherRunning(DbUpdateException exception)
        => exception.InnerException is PostgresException inner && IsAnotherRunning(inner);

    private static bool IsAnotherRunning(PostgresException exception)
        => exception is
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: EncodeJobConfiguration.RunningIndexName,
        };

    private static bool IsAnotherJobsArtefact(DbUpdateException exception)
        => exception.InnerException is PostgresException inner && IsAnotherJobsArtefact(inner);

    private static bool IsAnotherJobsArtefact(PostgresException exception)
        => exception is
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: EncodeJobConfiguration.ArtefactIndexName,
        };

    private sealed record HeldRow(EncodeJobStatus Status, int Attempt, uint Version);
}

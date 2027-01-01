using System.Linq.Expressions;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class RecordingDirectory(CarinaDbContext context) : IRecordingDirectory
{
    private const int MostAttemptsAtANote = 3;

    public async Task<RecordingListing> ListAsync(
        RecordingQuery query,
        QualityBands bands,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(bands);

        IQueryable<Recording> found = SearchableText.Carrying(
            context.Set<Recording>().AsNoTracking(),
            query.Keyword.Words);

        if (query.Standing is { } standing)
        {
            found = standing is RecordingStanding.InFlight
                ? found.Where(recording => recording.Outcome == null)
                : found.Where(recording => recording.Outcome != null);
        }

        if (query.Outcomes.Count > 0)
        {
            found = EndedAnyOf(found, query.Outcomes);
        }

        if (query.Drops is { } drops)
        {
            found = drops switch
            {
                DropReading.Dropped => found.Where(recording =>
                    recording.CcMeasured && recording.CcDroppedPackets > 0),
                DropReading.Clean => found.Where(RecordingQuality.CountedClean(bands)),
                _ => found.Where(recording => !recording.CcMeasured),
            };
        }

        if (query.Channels.Count > 0)
        {
            found = OnAnyOf(found, query.Channels);
        }

        if (query.From is { } from)
        {
            found = found.Where(recording => recording.StartedAtActual >= from);
        }

        if (query.To is { } to)
        {
            found = found.Where(recording => recording.StartedAtActual < to);
        }

        int total = await found.CountAsync(cancellationToken);
        IQueryable<Recording> onwards = query.After is { } after ? Beyond(found, after) : found;
        int ahead = query.After is null
            ? (query.Page - 1) * query.PerPage
            : total - await onwards.CountAsync(cancellationToken);
        IQueryable<Recording> ordered = Ordered(onwards, query.Sort, query.Descending);

        List<Recording> read = await (query.After is null ? ordered.Skip(ahead) : ordered)
            .Take(query.PerPage + 1)
            .ToListAsync(cancellationToken);

        return RecordingListing.Of(read, total, ahead, query);
    }

    public async Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return await context.Set<Recording>()
            .AsNoTracking()
            .FirstOrDefaultAsync(recording => recording.Id == id, cancellationToken);
    }

    public async Task<RecordingHalt> HaltAsync(
        RecordingId id,
        RecordingStopReason reason,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(reason);

        Recording? recording = await context.Set<Recording>()
            .FirstOrDefaultAsync(held => held.Id == id, cancellationToken);

        if (recording is null)
        {
            return RecordingHalt.NoSuchRecording;
        }

        if (!recording.IsInFlight)
        {
            return RecordingHalt.AlreadyEnded;
        }

        recording.Note(new OutcomeDetail(RecordingFault.StoppedByHand, null, reason.Value, at));
        recording.Abort(at);

        await context.SaveChangesAsync(cancellationToken);

        return RecordingHalt.Written;
    }

    public async Task<RecordingErasureNote> NoteErasureAsync(
        RecordingId id,
        RecordingErasure erasure,
        DateTime at,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(erasure);

        for (int attempt = 1; ; attempt++)
        {
            Recording? recording = await context.Set<Recording>()
                .FirstOrDefaultAsync(held => held.Id == id, cancellationToken);

            if (recording is null)
            {
                return RecordingErasureNote.NoSuchRecording;
            }

            if (recording.IsInFlight)
            {
                return RecordingErasureNote.StillRecording;
            }

            recording.Erased(erasure, at);

            try
            {
                await context.SaveChangesAsync(cancellationToken);

                return RecordingErasureNote.Noted;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MostAttemptsAtANote)
            {
                context.ChangeTracker.Clear();
            }
        }
    }

    public async Task<RecordingDiscard> DiscardAsync(RecordingId id, OutputRoot erasedFrom, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(erasedFrom);

        int discarded = await context.Set<Recording>()
            .Where(recording => recording.Id == id && recording.Outcome != null && recording.OutputRoot == erasedFrom)
            .ExecuteDeleteAsync(cancellationToken);

        if (discarded > 0)
        {
            return RecordingDiscard.Discarded;
        }

        bool? stillWritten = await context.Set<Recording>()
            .Where(recording => recording.Id == id)
            .Select(recording => (bool?)(recording.Outcome == null))
            .FirstOrDefaultAsync(cancellationToken);

        return stillWritten switch
        {
            null => RecordingDiscard.NoSuchRecording,
            true => RecordingDiscard.StillRecording,
            false => RecordingDiscard.OnAnotherDisk,
        };
    }

    private static IOrderedQueryable<Recording> Ordered(IQueryable<Recording> found, RecordingSort sort, bool descending)
        => (sort, descending) switch
        {
            (RecordingSort.ProgrammeStartsAt, false) => found
                .OrderBy(recording => recording.ProgrammeStartsAt)
                .ThenBy(recording => recording.Id),
            (RecordingSort.ProgrammeStartsAt, true) => found
                .OrderByDescending(recording => recording.ProgrammeStartsAt)
                .ThenByDescending(recording => recording.Id),
            (_, true) => found
                .OrderByDescending(recording => recording.StartedAtActual)
                .ThenByDescending(recording => recording.Id),
            _ => found
                .OrderBy(recording => recording.StartedAtActual)
                .ThenBy(recording => recording.Id),
        };

    private static IQueryable<Recording> Beyond(IQueryable<Recording> found, RecordingCursor after)
    {
        DateTime key = after.Key;
        RecordingId id = after.Id;

        return (after.Sort, after.Descending) switch
        {
            (RecordingSort.ProgrammeStartsAt, false) => found.Where(recording =>
                EF.Functions.GreaterThan(ValueTuple.Create(recording.ProgrammeStartsAt, recording.Id), ValueTuple.Create(key, id))),
            (RecordingSort.ProgrammeStartsAt, true) => found.Where(recording =>
                EF.Functions.LessThan(ValueTuple.Create(recording.ProgrammeStartsAt, recording.Id), ValueTuple.Create(key, id))),
            (_, true) => found.Where(recording =>
                EF.Functions.LessThan(ValueTuple.Create(recording.StartedAtActual, recording.Id), ValueTuple.Create(key, id))),
            _ => found.Where(recording =>
                EF.Functions.GreaterThan(ValueTuple.Create(recording.StartedAtActual, recording.Id), ValueTuple.Create(key, id))),
        };
    }

    private static IQueryable<Recording> EndedAnyOf(
        IQueryable<Recording> found,
        IReadOnlyList<RecordingOutcome> outcomes)
    {
        Expression<Func<Recording, bool>> nowhere = recording => false;

        return found.Where(outcomes.Aggregate(nowhere, (carried, outcome) => Either(carried, Ended(outcome))));
    }

    private static IQueryable<Recording> OnAnyOf(
        IQueryable<Recording> found,
        IReadOnlyList<ProgrammeService> services)
    {
        Expression<Func<Recording, bool>> nowhere = recording => false;

        return found.Where(services.Aggregate(nowhere, (carried, service) => Either(carried, On(service))));
    }

    private static Expression<Func<Recording, bool>> Ended(RecordingOutcome outcome)
        => recording => recording.Outcome == outcome;

    private static Expression<Func<Recording, bool>> On(ProgrammeService service)
    {
        var network = new NetworkId(service.NetworkId);
        var carried = new ServiceId(service.ServiceId);

        return recording => recording.NetworkId == network && recording.ServiceId == carried;
    }

    private static Expression<Func<Recording, bool>> Either(
        Expression<Func<Recording, bool>> left,
        Expression<Func<Recording, bool>> right)
    {
        ParameterExpression recording = left.Parameters[0];
        Expression rejoined = new Rebound(right.Parameters[0], recording).Visit(right.Body);

        return Expression.Lambda<Func<Recording, bool>>(
            Expression.OrElse(left.Body, rejoined),
            recording);
    }

    private sealed class Rebound(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == from ? to : base.VisitParameter(node);
    }
}

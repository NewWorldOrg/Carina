using Carina.Domain.Recordings;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class RecordingMoveRepository(CarinaDbContext context) : IRecordingMoveRepository
{
    public const long WriterLock = 5_243_197_610_110;

    private static readonly string TakeTurnSql = $"SELECT pg_advisory_xact_lock({WriterLock})";

    public async Task TakeTurnAsync(CancellationToken cancellationToken)
        => await context.Database.ExecuteSqlRawAsync(TakeTurnSql, cancellationToken);

    public async Task<IReadOnlyList<RecordingMove>> ListAsync(CancellationToken cancellationToken)
        => await context.Set<RecordingMove>()
            .AsNoTracking()
            .OrderBy(move => move.AskedAt)
            .ThenBy(move => move.RecordingId)
            .ToListAsync(cancellationToken);

    public async Task<RecordingMove?> FindAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        return await context.Set<RecordingMove>()
            .AsNoTracking()
            .FirstOrDefaultAsync(move => move.RecordingId == recording, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<RecordingId, RecordingMove>> FindEachAsync(
        IReadOnlyCollection<RecordingId> recordings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        List<RecordingId> asked = [.. recordings];

        return await context.Set<RecordingMove>()
            .AsNoTracking()
            .Where(move => asked.Contains(move.RecordingId))
            .ToDictionaryAsync(move => move.RecordingId, cancellationToken);
    }

    public async Task<int> AskAsync(IReadOnlyList<RecordingMove> asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        int written = 0;

        foreach (RecordingMove move in asked)
        {
            Guid recording = move.RecordingId.Value;
            string from = move.From.Value;
            string to = move.To.Value;
            string step = RecordingMoveSteps.Word(move.Step);

            written += await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO recording_move (recording_id, from_disk, to_disk, step, reason, bytes, asked_at, changed_at)
                SELECT {recording}, {from}, {to}, {step}, {move.Reason}, {move.Bytes}, {move.AskedAt}, {move.ChangedAt}
                WHERE EXISTS (SELECT 1 FROM recording WHERE id = {recording} AND output_root = {from})
                ON CONFLICT (recording_id) DO UPDATE SET
                    from_disk = excluded.from_disk,
                    to_disk = excluded.to_disk,
                    step = excluded.step,
                    reason = excluded.reason,
                    bytes = excluded.bytes,
                    asked_at = excluded.asked_at,
                    changed_at = excluded.changed_at
                WHERE recording_move.step IN ('done', 'failed')
                """,
                cancellationToken);
        }

        return written;
    }

    public async Task<bool> StepAsync(RecordingMove before, RecordingMove after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        if (!before.RecordingId.Equals(after.RecordingId))
        {
            throw new ArgumentException("A move steps on from where it was itself, never from where another was.", nameof(after));
        }

        Guid recording = before.RecordingId.Value;
        string was = RecordingMoveSteps.Word(before.Step);
        string now = RecordingMoveSteps.Word(after.Step);

        return await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE recording_move
            SET step = {now}, reason = {after.Reason}, changed_at = {after.ChangedAt}
            WHERE recording_id = {recording} AND step = {was} AND reason IS NOT DISTINCT FROM {before.Reason}
            """,
            cancellationToken) is 1;
    }

    public async Task<bool> RemoveAsync(RecordingMove before, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);

        Guid recording = before.RecordingId.Value;
        string was = RecordingMoveSteps.Word(before.Step);

        return await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM recording_move
            WHERE recording_id = {recording} AND step = {was} AND reason IS NOT DISTINCT FROM {before.Reason}
            """,
            cancellationToken) is 1;
    }

    public async Task<bool> WithdrawAsync(RecordingId recording, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recording);

        Guid id = recording.Value;

        return await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM recording_move WHERE recording_id = {id} AND step = 'waiting'",
            cancellationToken) is 1;
    }

    public async Task<int> ForgetAsync(OutputRoot from, RecordingMoveStep ended, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);

        string disk = from.Value;
        string step = RecordingMoveSteps.Word(ended);

        return await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM recording_move WHERE from_disk = {disk} AND step = {step}",
            cancellationToken);
    }

    public async Task<int> ForgetAsync(
        IReadOnlyCollection<RecordingId> recordings,
        RecordingMoveStep ended,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        Guid[] named = [.. recordings.Select(recording => recording.Value)];
        string step = RecordingMoveSteps.Word(ended);

        return await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM recording_move WHERE recording_id = ANY({named}) AND step = {step}",
            cancellationToken);
    }

    public async Task<IReadOnlyList<MoveCandidate>> OnDiskAsync(OutputRoot disk, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(disk);

        return await AsCandidatesAsync(context.Set<Recording>().Where(recording => recording.OutputRoot == disk), cancellationToken);
    }

    public async Task<IReadOnlyList<MoveCandidate>> CandidatesAsync(
        IReadOnlyList<RecordingId> recordings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recordings);

        List<RecordingId> asked = [.. recordings];

        return await AsCandidatesAsync(context.Set<Recording>().Where(recording => asked.Contains(recording.Id)), cancellationToken);
    }

    private static async Task<IReadOnlyList<MoveCandidate>> AsCandidatesAsync(
        IQueryable<Recording> recordings,
        CancellationToken cancellationToken)
    {
        List<Row> rows = await recordings
            .AsNoTracking()
            .OrderBy(recording => recording.StartedAtActual)
            .ThenBy(recording => recording.Id)
            .Select(recording => new Row(
                recording.Id,
                recording.OutputRoot,
                recording.FileSizeObserved,
                recording.WrittenDurationMs,
                recording.CcTotalPackets,
                recording.OutcomeDetail,
                recording.Outcome == null,
                recording.ExpectedWindowStart,
                recording.ExpectedWindowEnd))
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row => new MoveCandidate(
                row.Id,
                row.Disk,
                RecordingFaults.SizeAsWeighed(row.FileSizeObserved, row.OutcomeDetail),
                row.InFlight,
                row.WindowStart,
                row.WindowEnd)
            {
                MayHaveLeftAFile = RecordingFaults.MayHaveLeftAFile(
                    row.FileSizeObserved,
                    row.WrittenDurationMs,
                    row.PacketsCounted,
                    row.OutcomeDetail),
            }),
        ];
    }

    private sealed record Row(
        RecordingId Id,
        OutputRoot Disk,
        long? FileSizeObserved,
        long WrittenDurationMs,
        long? PacketsCounted,
        IReadOnlyList<OutcomeDetail> OutcomeDetail,
        bool InFlight,
        DateTime WindowStart,
        DateTime WindowEnd);
}

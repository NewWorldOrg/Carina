namespace Carina.Domain.Recordings;

public sealed record MoveCandidate(
    RecordingId Id,
    OutputRoot Disk,
    long? Bytes,
    bool InFlight,
    DateTime WindowStart,
    DateTime WindowEnd)
{
    public bool MayHaveLeftAFile { get; init; } = Bytes is not null;
}

public interface IRecordingMoveRepository
{
    Task TakeTurnAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RecordingMove>> ListAsync(CancellationToken cancellationToken);

    Task<RecordingMove?> FindAsync(RecordingId recording, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<RecordingId, RecordingMove>> FindEachAsync(
        IReadOnlyCollection<RecordingId> recordings,
        CancellationToken cancellationToken);

    Task<int> AskAsync(IReadOnlyList<RecordingMove> asked, CancellationToken cancellationToken);

    Task<bool> StepAsync(RecordingMove before, RecordingMove after, CancellationToken cancellationToken);

    Task<bool> RemoveAsync(RecordingMove before, CancellationToken cancellationToken);

    Task<bool> WithdrawAsync(RecordingId recording, CancellationToken cancellationToken);

    Task<int> ForgetAsync(OutputRoot from, RecordingMoveStep ended, CancellationToken cancellationToken);

    Task<int> ForgetAsync(
        IReadOnlyCollection<RecordingId> recordings,
        RecordingMoveStep ended,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<MoveCandidate>> OnDiskAsync(OutputRoot disk, CancellationToken cancellationToken);

    Task<IReadOnlyList<MoveCandidate>> CandidatesAsync(
        IReadOnlyList<RecordingId> recordings,
        CancellationToken cancellationToken);
}

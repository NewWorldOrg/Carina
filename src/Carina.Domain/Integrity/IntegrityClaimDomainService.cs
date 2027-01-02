using Carina.Domain.Recordings;

namespace Carina.Domain.Integrity;

public sealed record IntegrityClaims(IReadOnlyList<LedgerFile> Ledger, IReadOnlyList<DeclaredFile> Declared)
{
    public bool Claim(IntegrityFinding finding) => StrayFileDisposal.Claimed(finding, Ledger, Declared);
}

public sealed class IntegrityClaimDomainService(
    IRecordingLedger ledger,
    IEncodeWorkLedger encodeWork,
    IWrittenFileSurvey written,
    IOutputRootMounts mounts,
    IRecordingMoveRepository moves)
{
    public async Task<IntegrityClaims> ReadAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<LedgerFile> rows = await ledger.ListAsync(cancellationToken);
        IReadOnlyList<DeclaredFile> declared = written.Claimed(rows, await encodeWork.ListAsync(cancellationToken));

        return new IntegrityClaims(
            rows,
            [.. declared, .. MarksOfDisks(rows), .. HeldByMoves(await moves.ListAsync(cancellationToken))]);
    }

    private static IEnumerable<DeclaredFile> HeldByMoves(IReadOnlyList<RecordingMove> underWay)
        => underWay
            .SelectMany(move => move.FilesHeld)
            .Select(file => new DeclaredFile(file.Root, file.Name));

    private IEnumerable<DeclaredFile> MarksOfDisks(IReadOnlyList<LedgerFile> rows)
        => mounts.All()
            .Select(mounted => mounted.Root)
            .Concat(rows.Select(row => row.Root))
            .Distinct()
            .Select(root => new DeclaredFile(root, DiskFolder.Mark));

    public async Task<bool> ClaimsAsync(IntegrityFinding finding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(finding);

        return (await ReadAsync(cancellationToken)).Claim(finding);
    }
}

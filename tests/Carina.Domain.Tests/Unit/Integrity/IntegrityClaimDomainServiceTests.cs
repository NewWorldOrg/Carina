using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.TestSupport;

using static Carina.Domain.Tests.Unit.Integrity.IntegrityFixtures;

namespace Carina.Domain.Tests.Unit.Integrity;

[Trait("Category", "Unit")]
public sealed class IntegrityClaimDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldLedger ledger = new();

    private readonly HeldEncodeWork encodeWork = new();

    private readonly PicturesOfEveryRow written = new();

    private readonly HeldOutputRootMounts mounts = new();

    private readonly HeldRecordingMoves moves = new();

    private IntegrityClaimDomainService Claims => new(ledger, encodeWork, written, mounts, moves);

    [Theory(DisplayName = "7.4: while a recording is being moved, its file on the disk it leaves, its file on the disk it goes to and the half-written file there are all claimed, so a check deletes none of them")]
    [InlineData(RecordingMoveStep.Waiting)]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public async Task TheThreeFilesOfAMoveUnderWayAreClaimed(RecordingMoveStep step)
    {
        RecordingId moved = Id(7);
        moves.Hold(Move(moved, step));

        string file = RecordingMove.FileOf(moved);

        Assert.True(await Claims.ClaimsAsync(Stray(Primary, file), Cancel));
        Assert.True(await Claims.ClaimsAsync(Stray(Shelf, file), Cancel));
        Assert.True(await Claims.ClaimsAsync(Stray(Shelf, RecordingMove.HalfWrittenPrefix + file), Cancel));
        Assert.False(await Claims.ClaimsAsync(Stray(Primary, RecordingMove.HalfWrittenPrefix + file), Cancel));
    }

    [Theory(DisplayName = "7.4: a move that is done or failed claims nothing, so what it left behind is found like any other file")]
    [InlineData(RecordingMoveStep.Done)]
    [InlineData(RecordingMoveStep.Failed)]
    public async Task AMoveThatHasEndedClaimsNothing(RecordingMoveStep step)
    {
        RecordingId moved = Id(7);
        moves.Hold(Move(moved, step));

        Assert.False(await Claims.ClaimsAsync(Stray(Shelf, RecordingMove.FileOf(moved)), Cancel));
        Assert.False(await Claims.ClaimsAsync(Stray(Shelf, RecordingMove.HalfWrittenPrefix + RecordingMove.FileOf(moved)), Cancel));
    }

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static RecordingMove Move(RecordingId moved, RecordingMoveStep step)
    {
        DateTime at = new(2026, 8, 24, 12, 0, 0, DateTimeKind.Utc);
        RecordingMove waiting = RecordingMove.Asked(moved, Primary, Shelf, 100, at);

        return step switch
        {
            RecordingMoveStep.Waiting => waiting,
            RecordingMoveStep.Copying => waiting.Begun(at),
            RecordingMoveStep.Switched => waiting.Begun(at).InPlace(at),
            RecordingMoveStep.Done => waiting.Begun(at).InPlace(at).Finished(at),
            _ => waiting.Begun(at).GivenUp("copyFailed", at),
        };
    }

    [Fact(DisplayName = "BR-KD-025: what the ledgers claim is the recording rows, the files encode work declares and what the places this process writes into add for every row")]
    public async Task TheClaimsAreTheRowsTheEncodeWorkAndWhatThePlacesAdd()
    {
        LedgerFile row = Complete(Primary, "one.m2ts", 100, seed: 1);
        DeclaredFile working = new(Encodes, "two.encoding");
        ledger.Rows.Add(row);
        encodeWork.Declared.Add(working);

        IntegrityClaims claims = await Claims.ReadAsync(Cancel);

        Assert.Equal([row], claims.Ledger);
        Assert.Equal(
            [working, new DeclaredFile(Pictures, Id(1).Wire + ".jpg"), new DeclaredFile(Primary, DiskFolder.Mark)],
            claims.Declared);
        Assert.Equal([row], written.AskedWith);
    }

    [Fact(DisplayName = "BR-LD-009: a file a recording row names is claimed, and so is one encode work in hand declares")]
    public async Task AFileARowOrEncodeWorkNamesIsClaimed()
    {
        ledger.Rows.Add(Complete(Primary, "one.m2ts", 100));
        encodeWork.Declared.Add(new DeclaredFile(Encodes, "two.encoding"));

        Assert.True(await Claims.ClaimsAsync(Stray(Primary, "one.m2ts"), Cancel));
        Assert.True(await Claims.ClaimsAsync(Stray(Encodes, "two.encoding"), Cancel));
    }

    [Fact(DisplayName = "BR-KD-025: the picture of a recording row is claimed in the place pictures are drawn into")]
    public async Task APictureOfARowIsClaimed()
    {
        ledger.Rows.Add(Complete(Primary, "one.m2ts", 100, seed: 4));

        Assert.True(await Claims.ClaimsAsync(Stray(Pictures, Id(4).Wire + ".jpg"), Cancel));
    }

    [Fact(DisplayName = "BR-LD-009: a file nothing names is not claimed")]
    public async Task AFileNothingNamesIsNotClaimed()
    {
        ledger.Rows.Add(Complete(Primary, "one.m2ts", 100));
        encodeWork.Declared.Add(new DeclaredFile(Encodes, "two.encoding"));

        Assert.False(await Claims.ClaimsAsync(Stray(Primary, "leftover.tmp"), Cancel));
        Assert.False(await Claims.ClaimsAsync(Stray(Encodes, "one.m2ts"), Cancel));
    }

    [Fact(DisplayName = "the mark the driver keeps at the top of a disk is claimed once in every recording root, one this process knows the place of or one only a row names, and nowhere else: not deeper in the root, not in a place that is no recording root")]
    public async Task TheMarkOfADiskIsClaimedAtTheTopOfEveryRecordingRoot()
    {
        mounts.Hold(new StorageRootPath(Primary, "/srv/made-up/recordings"), new StorageRootPath(Bulk, "/srv/made-up/disks/shelf-a/carina"));
        OutputRoot onlyInTheLedger = new("shelf-b-4e5f6a7b");
        ledger.Rows.Add(Complete(Bulk, "one.m2ts", 100, seed: 1));
        ledger.Rows.Add(Complete(onlyInTheLedger, "two.m2ts", 100, seed: 2));

        IntegrityClaims claims = await Claims.ReadAsync(Cancel);

        Assert.Equal(".carina-disk", DiskFolder.Mark);
        Assert.Equal(
            [new DeclaredFile(Primary, ".carina-disk"), new DeclaredFile(Bulk, ".carina-disk"), new DeclaredFile(onlyInTheLedger, ".carina-disk")],
            claims.Declared.Where(file => file.Path == ".carina-disk"));
        Assert.True(await Claims.ClaimsAsync(Stray(onlyInTheLedger, ".carina-disk"), Cancel));
        Assert.True(await Claims.ClaimsAsync(Stray(Bulk, ".carina-disk"), Cancel));
        Assert.False(await Claims.ClaimsAsync(Stray(Bulk, "kept/.carina-disk"), Cancel));
        Assert.False(await Claims.ClaimsAsync(Stray(Bulk, "..carina-disk.0a1b2c3d4e5f6a7b"), Cancel));
        Assert.False(await Claims.ClaimsAsync(Stray(Encodes, ".carina-disk"), Cancel));
    }

    private static IntegrityFinding Stray(OutputRoot root, string path)
        => IntegrityFinding.NoLedgerRow(Check, root, path, 64, At, At.AddMinutes(-5));

    private sealed class HeldLedger : IRecordingLedger
    {
        public List<LedgerFile> Rows { get; } = [];

        public Task<IReadOnlyList<LedgerFile>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<LedgerFile>>([.. Rows]);
    }

    private sealed class HeldEncodeWork : IEncodeWorkLedger
    {
        public List<DeclaredFile> Declared { get; } = [];

        public Task<IReadOnlyList<DeclaredFile>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<DeclaredFile>>([.. Declared]);
    }

    private sealed class PicturesOfEveryRow : IWrittenFileSurvey
    {
        public IReadOnlyList<LedgerFile> AskedWith { get; private set; } = [];

        public IReadOnlyList<OutputRoot> Places => [Pictures];

        public Task<RootListing> ListAsync(OutputRoot place, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public IReadOnlyList<DeclaredFile> Claimed(IReadOnlyList<LedgerFile> ledger, IReadOnlyList<DeclaredFile> declared)
        {
            AskedWith = ledger;

            return [.. declared, .. ledger.Select(row => new DeclaredFile(Pictures, row.Id.Wire + ".jpg"))];
        }

        public IReadOnlyList<DrawnPicture> Drawn(IReadOnlyList<LedgerFile> ledger) => throw new NotSupportedException();
    }
}

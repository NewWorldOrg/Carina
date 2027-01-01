using Carina.Domain.Base;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingDisposalDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldRecordings recordings = new();

    private readonly EncodesUnderWay encodes = new();

    private readonly HeldRecordingMoves moves = new();

    private readonly RecordingDisposals disposals = new();

    private RecordingDisposalDomainService Disposal => new(recordings, encodes, moves, disposals, new UnguardedWrites());

    [Fact(DisplayName = "BR-LS-001: a recording that has ended and has no encode under way is thrown away")]
    public async Task ARecordingThatHasEndedIsThrownAway()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Null(disposal.Refusal);
        Assert.Equal(ended.Id, disposal.Recording?.Id);
    }

    [Fact(DisplayName = "BR-LS-001: a recording the ledger does not hold is not thrown away")]
    public async Task ARecordingTheLedgerDoesNotHoldIsNotThrownAway()
    {
        using RecordingDisposal disposal = await Disposal.WeighAsync(RecordingId.New(), Cancel);

        Assert.Equal(RecordingDisposalRefusal.NoSuchRecording, disposal.Refusal);
    }

    [Fact(DisplayName = "1.5: a recording is weighed in the turn its move takes, and from then until the weighing is let go it is being thrown away")]
    public async Task ARecordingIsWeighedInTheTurnAndIsBeingThrownAwayUntilLetGo()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);

        RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Equal(1, moves.Turns);
        Assert.True(disposals.IsUnderWay(ended.Id));

        disposal.Dispose();

        Assert.False(disposals.IsUnderWay(ended.Id));
    }

    [Fact(DisplayName = "1.5: a recording already being thrown away is not weighed a second time, and the first throwing away goes on")]
    public async Task ARecordingAlreadyBeingThrownAwayIsNotWeighedTwice()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        using RecordingDisposal first = await Disposal.WeighAsync(ended.Id, Cancel);

        using RecordingDisposal second = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.AlreadyBeingThrownAway, second.Refusal);
        Assert.Null(second.Recording);

        second.Dispose();

        Assert.True(disposals.IsUnderWay(ended.Id));
    }

    [Fact(DisplayName = "1.5: a recording that is refused is not being thrown away")]
    public async Task ARecordingThatIsRefusedIsNotBeingThrownAway()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        encodes.UnderWay.Add(ended.Id);

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.BeingEncoded, disposal.Refusal);
        Assert.False(disposals.IsUnderWay(ended.Id));
    }

    [Fact(DisplayName = "1.5: a weighing that could not be written leaves the recording not being thrown away")]
    public async Task AWeighingThatCouldNotBeWrittenLeavesNoMark()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        RecordingDisposalDomainService failing = new(recordings, encodes, moves, disposals, new WritesThatFailAtTheEnd());

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WeighAsync(ended.Id, Cancel));

        Assert.False(disposals.IsUnderWay(ended.Id));
    }

    [Fact(DisplayName = "1.5: the row of a recording whose file is gone is taken away in the turn, while the recording is on the disk the file was taken from")]
    public async Task TheRowGoesInTheTurnWhileTheRecordingIsOnTheDiskTheFileWasTakenFrom()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        RecordingDiscard discard = await Disposal.DiscardAsync(disposal, Cancel);

        Assert.Equal(RecordingDiscard.Discarded, discard);
        Assert.Equal(2, moves.Turns);
        Assert.Empty(recordings.Recordings);
    }

    [Theory(DisplayName = "1.5: the row of a recording a move has taken up since its file was taken away stays, whichever step that move is at")]
    [InlineData(RecordingMoveStep.Waiting)]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public async Task TheRowStaysWhenAMoveHasTakenTheRecordingUp(RecordingMoveStep step)
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);
        RecordingMove waiting = RecordingMove.Asked(ended.Id, ended.OutputRoot, Shelf, 1_200_000, RecordingFactory.Now);
        moves.Hold(step switch
        {
            RecordingMoveStep.Waiting => waiting,
            RecordingMoveStep.Copying => waiting.Begun(RecordingFactory.Now),
            _ => waiting.Begun(RecordingFactory.Now).InPlace(RecordingFactory.Now),
        });

        RecordingDiscard discard = await Disposal.DiscardAsync(disposal, Cancel);

        Assert.Equal(RecordingDiscard.BeingMoved, discard);
        Assert.Single(recordings.Recordings);
        Assert.Equal(step, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "1.5: the row of a recording that is no longer on the disk its file was taken from stays")]
    public async Task TheRowStaysWhenTheRecordingIsOnAnotherDisk()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);
        ended.MovedTo(Shelf);

        RecordingDiscard discard = await Disposal.DiscardAsync(disposal, Cancel);

        Assert.Equal(RecordingDiscard.OnAnotherDisk, discard);
        Assert.Single(recordings.Recordings);
    }

    [Fact(DisplayName = "1.5: only a recording that was weighed and not refused has its row taken away")]
    public async Task OnlyAWeighedRecordingHasItsRowTakenAway()
    {
        using RecordingDisposal refused = await Disposal.WeighAsync(RecordingId.New(), Cancel);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Disposal.DiscardAsync(refused, Cancel));
    }

    [Fact(DisplayName = "BR-LS-001: a recording still being written is stopped before it is thrown away, whatever its encodes")]
    public async Task ARecordingStillBeingWrittenIsNotThrownAway()
    {
        Recording running = RecordingFactory.Started();
        recordings.Recordings.Add(running);
        encodes.UnderWay.Add(running.Id);

        using RecordingDisposal disposal = await Disposal.WeighAsync(running.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.StillBeingWritten, disposal.Refusal);
        Assert.Null(disposal.Recording);
    }

    [Fact(DisplayName = "BR-LS-001: a recording with an encode waiting or running keeps its files until that encode is called off")]
    public async Task ARecordingWithAnEncodeUnderWayIsNotThrownAway()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        encodes.UnderWay.Add(ended.Id);

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.BeingEncoded, disposal.Refusal);
    }

    [Fact(DisplayName = "BR-LS-001: the row of a recording whose files are gone stays while an encode queued meanwhile is under way")]
    public async Task TheRowStaysWhileAnEncodeQueuedMeanwhileIsUnderWay()
    {
        Recording ended = Ended();

        Assert.True(await Disposal.RowMayGoAsync(ended.Id, Cancel));

        encodes.UnderWay.Add(ended.Id);

        Assert.False(await Disposal.RowMayGoAsync(ended.Id, Cancel));
    }

    [Theory(DisplayName = "7.4: a recording whose copy is under way or whose row was switched is not thrown away, and its row stays")]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public async Task ARecordingBeingMovedIsNotThrownAway(RecordingMoveStep step)
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        RecordingMove copying = RecordingMove.Asked(ended.Id, ended.OutputRoot, Shelf, 1_200_000, RecordingFactory.Now)
            .Begun(RecordingFactory.Now);
        moves.Hold(step is RecordingMoveStep.Switched ? copying.InPlace(RecordingFactory.Now) : copying);

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.BeingMoved, disposal.Refusal);
        Assert.Null(disposal.Recording);
        Assert.Equal(step, Assert.Single(moves.Rows).Step);
    }

    [Fact(DisplayName = "7.4: a recording still waiting to be moved is thrown away, and its waiting row goes first")]
    public async Task ARecordingWaitingToBeMovedIsThrownAwayOnceItsRowIsGone()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        moves.Hold(RecordingMove.Asked(ended.Id, ended.OutputRoot, Shelf, 1_200_000, RecordingFactory.Now));

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Null(disposal.Refusal);
        Assert.Equal(ended.Id, disposal.Recording?.Id);
        Assert.Empty(moves.Rows);
    }

    [Fact(DisplayName = "7.4: a recording whose encode keeps it keeps its waiting row as well, so the refusal changes nothing")]
    public async Task ARefusalForAnEncodeLeavesTheWaitingRow()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        encodes.UnderWay.Add(ended.Id);
        moves.Hold(RecordingMove.Asked(ended.Id, ended.OutputRoot, Shelf, 1_200_000, RecordingFactory.Now));

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.BeingEncoded, disposal.Refusal);
        Assert.Single(moves.Rows);
    }

    [Theory(DisplayName = "7.4: a move that is done or failed keeps no recording from being thrown away")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMoveThatHasEndedKeepsNothing(bool failed)
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        RecordingMove copying = RecordingMove.Asked(ended.Id, ended.OutputRoot, Shelf, 1_200_000, RecordingFactory.Now)
            .Begun(RecordingFactory.Now);
        moves.Hold(failed
            ? copying.GivenUp("copyFailed", RecordingFactory.Now)
            : copying.InPlace(RecordingFactory.Now).Finished(RecordingFactory.Now));

        using RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Null(disposal.Refusal);
    }

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static Recording Ended()
    {
        Recording recording = RecordingFactory.Started();
        recording.Note(RecordingFactory.Fault());
        recording.Settle(RecordingOutcome.Truncated, 1_200_000, RecordingFactory.Now.AddMinutes(30));

        return recording;
    }

    private sealed class WritesThatFailAtTheEnd : IAtomicWrite
    {
        public async Task<T> AllOrNothingAsync<T>(Func<CancellationToken, Task<T>> write, CancellationToken cancellationToken)
        {
            await write(cancellationToken);

            throw new InvalidOperationException("The write was not kept.");
        }
    }

    private sealed class EncodesUnderWay : IRecordingEncodes
    {
        public HashSet<RecordingId> UnderWay { get; } = [];

        public Task<bool> AnyUnderWayAsync(RecordingId recordingId, CancellationToken cancellationToken)
            => Task.FromResult(UnderWay.Contains(recordingId));

        public Task<EncodesErased> EraseAsync(RecordingId recordingId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}

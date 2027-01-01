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

    private RecordingDisposalDomainService Disposal => new(recordings, encodes, moves);

    [Fact(DisplayName = "BR-LS-001: a recording that has ended and has no encode under way is thrown away")]
    public async Task ARecordingThatHasEndedIsThrownAway()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);

        RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

        Assert.Null(disposal.Refusal);
        Assert.Equal(ended.Id, disposal.Recording?.Id);
    }

    [Fact(DisplayName = "BR-LS-001: a recording the ledger does not hold is not thrown away")]
    public async Task ARecordingTheLedgerDoesNotHoldIsNotThrownAway()
        => Assert.Equal(
            RecordingDisposalRefusal.NoSuchRecording,
            (await Disposal.WeighAsync(RecordingId.New(), Cancel)).Refusal);

    [Fact(DisplayName = "BR-LS-001: a recording still being written is stopped before it is thrown away, whatever its encodes")]
    public async Task ARecordingStillBeingWrittenIsNotThrownAway()
    {
        Recording running = RecordingFactory.Started();
        recordings.Recordings.Add(running);
        encodes.UnderWay.Add(running.Id);

        RecordingDisposal disposal = await Disposal.WeighAsync(running.Id, Cancel);

        Assert.Equal(RecordingDisposalRefusal.StillBeingWritten, disposal.Refusal);
        Assert.Null(disposal.Recording);
    }

    [Fact(DisplayName = "BR-LS-001: a recording with an encode waiting or running keeps its files until that encode is called off")]
    public async Task ARecordingWithAnEncodeUnderWayIsNotThrownAway()
    {
        Recording ended = Ended();
        recordings.Recordings.Add(ended);
        encodes.UnderWay.Add(ended.Id);

        Assert.Equal(RecordingDisposalRefusal.BeingEncoded, (await Disposal.WeighAsync(ended.Id, Cancel)).Refusal);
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

        RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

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

        RecordingDisposal disposal = await Disposal.WeighAsync(ended.Id, Cancel);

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

        Assert.Equal(RecordingDisposalRefusal.BeingEncoded, (await Disposal.WeighAsync(ended.Id, Cancel)).Refusal);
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

        Assert.Null((await Disposal.WeighAsync(ended.Id, Cancel)).Refusal);
    }

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static Recording Ended()
    {
        Recording recording = RecordingFactory.Started();
        recording.Note(RecordingFactory.Fault());
        recording.Settle(RecordingOutcome.Truncated, 1_200_000, RecordingFactory.Now.AddMinutes(30));

        return recording;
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

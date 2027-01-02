using System.Text.Json;

using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveStandingTests
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static RecordingMove Asked => RecordingMove.Asked(RecordingId.New(), Primary, Shelf, 1_000, Noon);

    private static RecordingMoveStanding Standing(RecordingMoveState state) => new(Shelf, state, null, Primary, false);

    [Fact(DisplayName = "9.3: a recording nobody asked to move, and one whose move is done, say nothing of a move")]
    public void ARecordingWithNoMoveOrAFinishedOneSaysNothing()
    {
        Assert.Null(RecordingMoveStanding.Of(null));
        Assert.Null(RecordingMoveStanding.Of(Asked.Begun(Noon).InPlace(Noon).Finished(Noon)));
    }

    [Fact(DisplayName = "9.3: a move that waits says waiting, and one being copied or already switched says moving, each with where it goes and where it leaves")]
    public void AMoveSaysWhetherItWaitsOrMoves()
    {
        Assert.Equal(Standing(RecordingMoveState.Waiting), RecordingMoveStanding.Of(Asked));
        Assert.Equal(Standing(RecordingMoveState.Moving), RecordingMoveStanding.Of(Asked.Begun(Noon)));
        Assert.Equal(
            Standing(RecordingMoveState.Moving),
            RecordingMoveStanding.Of(Asked.Begun(Noon).InPlace(Noon)));
    }

    [Fact(DisplayName = "9.3: a move that was told to stop and has not been put away yet still says what it was doing, without a reason, and says it is stopping, also once it was put back to wait")]
    public void AMoveToldToStopStillSaysWhatItWasDoing()
    {
        RecordingMove told = Asked.Begun(Noon).ToBeStopped(Noon);

        Assert.Equal(Standing(RecordingMoveState.Moving) with { Stopping = true }, RecordingMoveStanding.Of(told));
        Assert.Equal(Standing(RecordingMoveState.Moving) with { Stopping = true }, RecordingMoveStanding.Of(told.InPlace(Noon)));
        Assert.Equal(Standing(RecordingMoveState.Waiting) with { Stopping = true }, RecordingMoveStanding.Of(told.PutBack(Noon)));
    }

    [Theory(DisplayName = "9.3: a move that failed says why in one of the values the screen knows, and a word it does not know as other")]
    [InlineData(MoveProblems.NoRoomLeft, RecordingMoveFailure.NoRoomLeft)]
    [InlineData(MoveProblems.SourceMissing, RecordingMoveFailure.SourceMissing)]
    [InlineData(MoveProblems.TargetHoldsAnotherFile, RecordingMoveFailure.TargetHoldsAnotherFile)]
    [InlineData(MoveProblems.TargetNotInPlace, RecordingMoveFailure.TargetNotInPlace)]
    [InlineData(MoveProblems.Mismatch, RecordingMoveFailure.Mismatch)]
    [InlineData(MoveProblems.CopyFailed, RecordingMoveFailure.CopyFailed)]
    [InlineData(MoveProblems.MoveUnderWay, RecordingMoveFailure.MoveUnderWay)]
    [InlineData(MoveProblems.DiskIsRecording, RecordingMoveFailure.DiskIsRecording)]
    [InlineData(RecordingMoveDomainService.NotWhereTheMoveLeftIt, RecordingMoveFailure.RecordingNotOnEitherDisk)]
    [InlineData("a-word-from-a-newer-driver", RecordingMoveFailure.Other)]
    public void AMoveThatFailedSaysWhy(string reason, RecordingMoveFailure expected)
        => Assert.Equal(
            Standing(RecordingMoveState.Failed) with { Reason = expected },
            RecordingMoveStanding.Of(Asked.Begun(Noon).GivenUp(reason, Noon)));

    [Fact(DisplayName = "9.3: each reason a move failed for is spelled on the wire exactly as the word written in its row")]
    public void EachReasonAMoveFailedForIsSpelledAsTheWordInItsRow()
    {
        string[] words =
        [
            MoveProblems.NoRoomLeft,
            MoveProblems.SourceMissing,
            MoveProblems.TargetHoldsAnotherFile,
            MoveProblems.TargetNotInPlace,
            MoveProblems.Mismatch,
            MoveProblems.CopyFailed,
            MoveProblems.MoveUnderWay,
            MoveProblems.DiskIsRecording,
            RecordingMoveDomainService.NotWhereTheMoveLeftIt,
            RecordingMoveDomainService.TargetLost,
        ];

        Assert.Equal(
            words,
            words.Select(word => JsonNamingPolicy.CamelCase.ConvertName(RecordingMoveStanding.FailureOf(word).ToString())));
    }
}

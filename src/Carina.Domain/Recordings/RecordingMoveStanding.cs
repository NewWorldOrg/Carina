using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public enum RecordingMoveState
{
    Waiting = 1,

    Moving = 2,

    Failed = 3,
}

public enum RecordingMoveFailure
{
    NoRoomLeft = 1,

    SourceMissing = 2,

    TargetHoldsAnotherFile = 3,

    TargetNotInPlace = 4,

    Mismatch = 5,

    CopyFailed = 6,

    MoveUnderWay = 7,

    DiskIsRecording = 8,

    RecordingNotOnEitherDisk = 9,

    Other = 10,
}

public sealed record RecordingMoveStanding(
    OutputRoot To,
    RecordingMoveState State,
    RecordingMoveFailure? Reason,
    OutputRoot From,
    bool Stopping)
{
    public static RecordingMoveStanding? Of(RecordingMove? row)
        => row?.Step switch
        {
            RecordingMoveStep.Waiting => At(row, RecordingMoveState.Waiting),
            RecordingMoveStep.Copying or RecordingMoveStep.Switched => At(row, RecordingMoveState.Moving),
            RecordingMoveStep.Failed => At(row, RecordingMoveState.Failed) with { Reason = FailureOf(row.WhyItFailed) },
            _ => null,
        };

    private static RecordingMoveStanding At(RecordingMove row, RecordingMoveState state)
        => new(row.To, state, null, row.From, row.StopAsked);

    public static RecordingMoveFailure FailureOf(string? reason)
        => reason switch
        {
            MoveProblems.NoRoomLeft => RecordingMoveFailure.NoRoomLeft,
            MoveProblems.SourceMissing => RecordingMoveFailure.SourceMissing,
            MoveProblems.TargetHoldsAnotherFile => RecordingMoveFailure.TargetHoldsAnotherFile,
            MoveProblems.TargetNotInPlace => RecordingMoveFailure.TargetNotInPlace,
            MoveProblems.Mismatch => RecordingMoveFailure.Mismatch,
            MoveProblems.CopyFailed => RecordingMoveFailure.CopyFailed,
            MoveProblems.MoveUnderWay => RecordingMoveFailure.MoveUnderWay,
            MoveProblems.DiskIsRecording => RecordingMoveFailure.DiskIsRecording,
            RecordingMoveDomainService.NotWhereTheMoveLeftIt => RecordingMoveFailure.RecordingNotOnEitherDisk,
            _ => RecordingMoveFailure.Other,
        };
}

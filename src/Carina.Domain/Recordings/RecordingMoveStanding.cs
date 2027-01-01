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

public sealed record RecordingMoveStanding(OutputRoot To, RecordingMoveState State, RecordingMoveFailure? Reason)
{
    public static RecordingMoveStanding? Of(RecordingMove? row)
        => row?.Step switch
        {
            RecordingMoveStep.Waiting => new RecordingMoveStanding(row.To, RecordingMoveState.Waiting, null),
            RecordingMoveStep.Copying or RecordingMoveStep.Switched
                => new RecordingMoveStanding(row.To, RecordingMoveState.Moving, null),
            RecordingMoveStep.Failed => new RecordingMoveStanding(row.To, RecordingMoveState.Failed, FailureOf(row.WhyItFailed)),
            _ => null,
        };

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

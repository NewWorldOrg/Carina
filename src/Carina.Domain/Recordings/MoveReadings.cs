using Carina.Domain.Driver;

using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public enum CopyStanding
{
    UnderWay = 1,

    Placed = 2,

    ToWait = 3,

    Failed = 4,

    OutOfRoom = 5,

    Unanswered = 6,

    Unheard = 7,
}

public sealed record CopyReading(CopyStanding Standing, string? Reason);

public enum SourceStanding
{
    Gone = 1,

    DiskAway = 2,

    Later = 3,

    TargetLost = 4,

    Failed = 5,
}

public sealed record SourceReading(SourceStanding Standing, string? Reason);

public static class MoveReadings
{
    private static readonly CopyReading Unanswered = new(CopyStanding.Unanswered, null);

    private static readonly IReadOnlySet<string> DiskIsAway = new HashSet<string>(StringComparer.Ordinal)
    {
        SessionRefusalTitles.UnknownOutputRoot,
        SessionRefusalTitles.OutputUnavailable,
    };

    private static readonly IReadOnlySet<string> NotNow = new HashSet<string>(StringComparer.Ordinal)
    {
        MoveProblems.MoveUnderWay,
        MoveProblems.DiskIsRecording,
        SessionRefusalTitles.RecordingInProgress,
    };

    private static readonly IReadOnlySet<string> SourceStaysForNow = new HashSet<string>(StringComparer.Ordinal)
    {
        SessionRefusalTitles.FileLeftBehind,
        SessionRefusalTitles.RecordingInProgress,
        SessionRefusalTitles.CapabilityMissing,
    };

    public static CopyReading OfAStart(DriverCall<RecordingMoveDto> call)
    {
        ArgumentNullException.ThrowIfNull(call);

        if (call.TryGetValue(out RecordingMoveDto? answered))
        {
            return OfState(answered);
        }

        return call.Problem is { } problem ? OfARefusal(problem.Title) : Unanswered;
    }

    public static CopyReading OfTheList(RecordingMove move, DriverCall<IReadOnlyList<RecordingMoveDto>> call)
    {
        ArgumentNullException.ThrowIfNull(move);
        ArgumentNullException.ThrowIfNull(call);

        if (!call.TryGetValue(out IReadOnlyList<RecordingMoveDto>? listed))
        {
            return Unanswered;
        }

        return listed.FirstOrDefault(answered => Asks(move, answered)) is { } heard
            ? OfState(heard)
            : new CopyReading(CopyStanding.Unheard, null);
    }

    public static bool SaysTheDriverMovesNothing<T>(DriverCall<T> call)
    {
        ArgumentNullException.ThrowIfNull(call);

        return string.Equals(call.Problem?.Title, SessionRefusalTitles.CapabilityMissing, StringComparison.Ordinal);
    }

    public static SourceReading OfTheSource(DriverCall<RecordingErasedDto> call)
    {
        ArgumentNullException.ThrowIfNull(call);

        if (call.TryGetValue(out _))
        {
            return new SourceReading(SourceStanding.Gone, null);
        }

        if (call.Problem is not { } problem)
        {
            return new SourceReading(SourceStanding.Later, null);
        }

        string why = Word(problem.Title);

        return new SourceReading(WhereTheSourceStands(why), why);
    }

    public static bool TheOldFileStays(SourceReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return string.Equals(reading.Reason, SessionRefusalTitles.FileLeftBehind, StringComparison.Ordinal);
    }

    public static bool ADiskTurnedItAway(CopyReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return ADiskIsAway(reading) || Waits(reading, MoveProblems.DiskIsRecording);
    }

    public static bool ADiskIsAway(CopyReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return reading is { Standing: CopyStanding.ToWait, Reason: { } why } && DiskIsAway.Contains(why);
    }

    public static MoveHold WhatHoldsIt(CopyReading putBack)
    {
        ArgumentNullException.ThrowIfNull(putBack);

        if (ADiskIsAway(putBack))
        {
            return MoveHold.Disk;
        }

        return AnotherMoveTurnedItAway(putBack) ? MoveHold.AnotherMove : MoveHold.Recording;
    }

    public static bool AnotherMoveTurnedItAway(CopyReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return Waits(reading, MoveProblems.MoveUnderWay);
    }

    private static bool Waits(CopyReading reading, string why)
        => reading.Standing is CopyStanding.ToWait && string.Equals(reading.Reason, why, StringComparison.Ordinal);

    private static SourceStanding WhereTheSourceStands(string why)
    {
        if (DiskIsAway.Contains(why))
        {
            return SourceStanding.DiskAway;
        }

        if (SourceStaysForNow.Contains(why))
        {
            return SourceStanding.Later;
        }

        return string.Equals(why, MoveProblems.TargetNotInPlace, StringComparison.Ordinal)
            ? SourceStanding.TargetLost
            : SourceStanding.Failed;
    }

    private static bool Asks(RecordingMove move, RecordingMoveDto answered)
        => string.Equals(answered.RecordingId, move.RecordingId.Wire, StringComparison.Ordinal)
           && string.Equals(answered.From, move.From.Value, StringComparison.Ordinal)
           && string.Equals(answered.To, move.To.Value, StringComparison.Ordinal);

    private static CopyReading OfState(RecordingMoveDto answered)
        => answered.State switch
        {
            MoveStates.Copying or MoveStates.Verifying => new CopyReading(CopyStanding.UnderWay, null),
            MoveStates.Placed => new CopyReading(CopyStanding.Placed, null),
            MoveStates.Stopped => new CopyReading(CopyStanding.ToWait, MoveStates.Stopped),
            MoveStates.Failed => OfAFailure(Word(answered.Problem ?? MoveStates.Failed)),
            _ => Unanswered,
        };

    private static CopyReading OfAFailure(string why)
    {
        if (DiskIsAway.Contains(why))
        {
            return new CopyReading(CopyStanding.ToWait, why);
        }

        return string.Equals(why, MoveProblems.NoRoomLeft, StringComparison.Ordinal)
            ? new CopyReading(CopyStanding.OutOfRoom, why)
            : new CopyReading(CopyStanding.Failed, why);
    }

    private static CopyReading OfARefusal(string title)
    {
        string why = Word(title);

        if (string.Equals(why, SessionRefusalTitles.CapabilityMissing, StringComparison.Ordinal))
        {
            return Unanswered;
        }

        return NotNow.Contains(why) ? new CopyReading(CopyStanding.ToWait, why) : OfAFailure(why);
    }

    private static string Word(string? said)
    {
        if (string.IsNullOrWhiteSpace(said))
        {
            return SessionRefusalTitles.Refused;
        }

        return said.Length > RecordingMove.MaxReasonLength ? said[..RecordingMove.MaxReasonLength] : said;
    }
}

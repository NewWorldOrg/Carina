using Carina.Domain.Driver;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class MoveReadingsTests
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly RecordingId Recording = new(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001"));

    private static readonly RecordingMove Move = RecordingMove
        .Asked(Recording, new OutputRoot("primary"), new OutputRoot("shelf-a-0a1b2c3d"), 1_000, Noon)
        .Begun(Noon);

    [Theory(DisplayName = "a start the driver took is under way while it copies or compares, and in place once it says placed")]
    [InlineData(MoveStates.Copying, CopyStanding.UnderWay)]
    [InlineData(MoveStates.Verifying, CopyStanding.UnderWay)]
    [InlineData(MoveStates.Placed, CopyStanding.Placed)]
    public void AStartTheDriverTookIsReadByItsState(string state, CopyStanding standing)
        => Assert.Equal(new CopyReading(standing, null), MoveReadings.OfAStart(Reached(Answer(state))));

    [Theory(DisplayName = "a start refused because a disk is away, the driver is busy or a programme is being recorded waits to be asked again")]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot)]
    [InlineData(SessionRefusalTitles.OutputUnavailable)]
    [InlineData(MoveProblems.MoveUnderWay)]
    [InlineData(MoveProblems.DiskIsRecording)]
    [InlineData(SessionRefusalTitles.RecordingInProgress)]
    public void AStartRefusedForNowWaits(string title)
        => Assert.Equal(new CopyReading(CopyStanding.ToWait, title), MoveReadings.OfAStart(Refused<RecordingMoveDto>(title)));

    [Theory(DisplayName = "a start turned away is read by what turned it away: one of its two disks, so that another pair of disks may be tried at once, or another move, so that nothing else is")]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot, true, false)]
    [InlineData(SessionRefusalTitles.OutputUnavailable, true, false)]
    [InlineData(MoveProblems.DiskIsRecording, true, false)]
    [InlineData(MoveProblems.MoveUnderWay, false, true)]
    [InlineData(SessionRefusalTitles.RecordingInProgress, false, false)]
    [InlineData(MoveProblems.SourceMissing, false, false)]
    public void AStartTurnedAwayIsReadByWhatTurnedItAway(string title, bool byADisk, bool byAnotherMove)
    {
        CopyReading reading = MoveReadings.OfAStart(Refused<RecordingMoveDto>(title));

        Assert.Equal(byADisk, MoveReadings.ADiskTurnedItAway(reading));
        Assert.Equal(byAnotherMove, MoveReadings.AnotherMoveTurnedItAway(reading));
    }

    [Theory(DisplayName = "a start refused for what waiting does not mend is a failure that keeps the driver's word")]
    [InlineData(MoveProblems.SourceMissing)]
    [InlineData(MoveProblems.TargetHoldsAnotherFile)]
    [InlineData(MoveProblems.TargetNotInPlace)]
    [InlineData(SessionRefusalTitles.Rejected)]
    [InlineData("somethingNewerDriversSay")]
    public void AStartRefusedForGoodFails(string title)
        => Assert.Equal(new CopyReading(CopyStanding.Failed, title), MoveReadings.OfAStart(Refused<RecordingMoveDto>(title)));

    [Fact(DisplayName = "a start refused for want of room fails, and says the rest headed to that disk fail with it")]
    public void AStartRefusedForWantOfRoomFailsTheRest()
        => Assert.Equal(
            new CopyReading(CopyStanding.OutOfRoom, MoveProblems.NoRoomLeft),
            MoveReadings.OfAStart(Refused<RecordingMoveDto>(MoveProblems.NoRoomLeft)));

    [Fact(DisplayName = "a start the driver did not answer, or an older driver could not take, decides nothing")]
    public void AStartNotAnsweredDecidesNothing()
    {
        Assert.Equal(
            CopyStanding.Unanswered,
            MoveReadings.OfAStart(DriverCall<RecordingMoveDto>.Unreachable("no answer in time")).Standing);
        Assert.Equal(
            CopyStanding.Unanswered,
            MoveReadings.OfAStart(Refused<RecordingMoveDto>(SessionRefusalTitles.CapabilityMissing)).Standing);
        Assert.Equal(CopyStanding.Unanswered, MoveReadings.OfAStart(Reached(Answer("aStateNewerDriversHave"))).Standing);
    }

    [Theory(DisplayName = "the copy the driver lists is read by its state")]
    [InlineData(MoveStates.Copying, null, CopyStanding.UnderWay, null)]
    [InlineData(MoveStates.Verifying, null, CopyStanding.UnderWay, null)]
    [InlineData(MoveStates.Placed, null, CopyStanding.Placed, null)]
    [InlineData(MoveStates.Stopped, null, CopyStanding.ToWait, MoveStates.Stopped)]
    [InlineData(MoveStates.Failed, SessionRefusalTitles.OutputUnavailable, CopyStanding.ToWait, SessionRefusalTitles.OutputUnavailable)]
    [InlineData(MoveStates.Failed, SessionRefusalTitles.UnknownOutputRoot, CopyStanding.ToWait, SessionRefusalTitles.UnknownOutputRoot)]
    [InlineData(MoveStates.Failed, MoveProblems.NoRoomLeft, CopyStanding.OutOfRoom, MoveProblems.NoRoomLeft)]
    [InlineData(MoveStates.Failed, MoveProblems.CopyFailed, CopyStanding.Failed, MoveProblems.CopyFailed)]
    [InlineData(MoveStates.Failed, MoveProblems.Mismatch, CopyStanding.Failed, MoveProblems.Mismatch)]
    [InlineData(MoveStates.Failed, MoveProblems.TargetHoldsAnotherFile, CopyStanding.Failed, MoveProblems.TargetHoldsAnotherFile)]
    [InlineData(MoveStates.Failed, null, CopyStanding.Failed, MoveStates.Failed)]
    public void TheCopyTheDriverListsIsReadByItsState(string state, string? problem, CopyStanding standing, string? reason)
        => Assert.Equal(
            new CopyReading(standing, reason),
            MoveReadings.OfTheList(Move, Reached<IReadOnlyList<RecordingMoveDto>>([Answer(state, problem)])));

    [Fact(DisplayName = "a failed copy that would not go away by waiting is never sent back to wait")]
    public void ACopyThatFailedForGoodDoesNotWaitAgain()
        => Assert.NotEqual(
            CopyStanding.ToWait,
            MoveReadings.OfTheList(Move, Reached<IReadOnlyList<RecordingMoveDto>>([Answer(MoveStates.Failed, MoveProblems.CopyFailed)])).Standing);

    [Fact(DisplayName = "a list without this move, or with the move of another recording or between other disks, has not heard of it")]
    public void AListWithoutThisMoveHasNotHeardOfIt()
    {
        RecordingMoveDto another = Answer(MoveStates.Placed) with { RecordingId = "0a1b2c3d00004000800000000000000f" };
        RecordingMoveDto elsewhere = Answer(MoveStates.Placed) with { To = "shelf-b-11223344" };
        RecordingMoveDto backwards = Answer(MoveStates.Placed) with { From = Move.To.Value, To = Move.From.Value };

        Assert.All(
            new IReadOnlyList<RecordingMoveDto>[] { [], [another], [elsewhere], [backwards] },
            listed => Assert.Equal(new CopyReading(CopyStanding.Unheard, null), MoveReadings.OfTheList(Move, Reached(listed))));
    }

    [Fact(DisplayName = "a list the driver did not give, as when a stop has not let go of the disk yet, decides nothing")]
    public void AListNotGivenDecidesNothing()
    {
        Assert.Equal(
            CopyStanding.Unanswered,
            MoveReadings.OfTheList(Move, Refused<IReadOnlyList<RecordingMoveDto>>(SessionRefusalTitles.OutputUnavailable)).Standing);
        Assert.Equal(
            CopyStanding.Unanswered,
            MoveReadings.OfTheList(Move, DriverCall<IReadOnlyList<RecordingMoveDto>>.Unreachable("no answer in time")).Standing);
    }

    [Theory(DisplayName = "the source is gone whether the driver removed it now or found it already removed")]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSourceIsGoneEitherWay(bool removedNow)
        => Assert.Equal(
            new SourceReading(SourceStanding.Gone, null),
            MoveReadings.OfTheSource(Reached(new RecordingErasedDto { RecordingId = Recording.Wire, FileRemoved = removedNow })));

    [Theory(DisplayName = "a source the driver would not remove is read by why")]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot, SourceStanding.DiskAway)]
    [InlineData(SessionRefusalTitles.OutputUnavailable, SourceStanding.DiskAway)]
    [InlineData(SessionRefusalTitles.FileLeftBehind, SourceStanding.Later)]
    [InlineData(SessionRefusalTitles.RecordingInProgress, SourceStanding.Later)]
    [InlineData(SessionRefusalTitles.CapabilityMissing, SourceStanding.Later)]
    [InlineData(MoveProblems.TargetNotInPlace, SourceStanding.TargetLost)]
    [InlineData(SessionRefusalTitles.Rejected, SourceStanding.Failed)]
    [InlineData("somethingNewerDriversSay", SourceStanding.Failed)]
    public void ASourceNotRemovedIsReadByWhy(string title, SourceStanding standing)
        => Assert.Equal(new SourceReading(standing, title), MoveReadings.OfTheSource(Refused<RecordingErasedDto>(title)));

    [Theory(DisplayName = "7.4: of the reasons a source is not removed, only the one that says its disk would not let go of the file means that the file stays")]
    [InlineData(SessionRefusalTitles.FileLeftBehind, true)]
    [InlineData(SessionRefusalTitles.RecordingInProgress, false)]
    [InlineData(SessionRefusalTitles.CapabilityMissing, false)]
    [InlineData(SessionRefusalTitles.OutputUnavailable, false)]
    [InlineData(MoveProblems.TargetNotInPlace, false)]
    public void OnlyADiskThatKeepsTheFileMeansThatItStays(string title, bool stays)
        => Assert.Equal(stays, MoveReadings.TheOldFileStays(MoveReadings.OfTheSource(Refused<RecordingErasedDto>(title))));

    [Fact(DisplayName = "a source the driver did not answer about is asked about again later")]
    public void ASourceNotAnsweredAboutIsForLater()
        => Assert.Equal(
            SourceStanding.Later,
            MoveReadings.OfTheSource(DriverCall<RecordingErasedDto>.Unreachable("no answer in time")).Standing);

    [Fact(DisplayName = "only a driver that does not declare the capability is read as one that moves nothing: one that did not answer, one that refused for another reason and one that answered may all be copying")]
    public void OnlyADriverWithoutTheCapabilityMovesNothing()
    {
        Assert.True(MoveReadings.SaysTheDriverMovesNothing(
            Refused<IReadOnlyList<RecordingMoveDto>>(SessionRefusalTitles.CapabilityMissing)));
        Assert.False(MoveReadings.SaysTheDriverMovesNothing(
            DriverCall<IReadOnlyList<RecordingMoveDto>>.Unreachable("no answer in time")));
        Assert.False(MoveReadings.SaysTheDriverMovesNothing(
            Refused<IReadOnlyList<RecordingMoveDto>>(SessionRefusalTitles.OutputUnavailable)));
        Assert.False(MoveReadings.SaysTheDriverMovesNothing(
            DriverCall<IReadOnlyList<RecordingMoveDto>>.Reached([])));
    }

    [Theory(DisplayName = "7.4: a row put back says what it waits for: the disk that is away, the other move of the driver, or the recording the copy made way for")]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot, MoveHold.Disk)]
    [InlineData(SessionRefusalTitles.OutputUnavailable, MoveHold.Disk)]
    [InlineData(MoveProblems.MoveUnderWay, MoveHold.AnotherMove)]
    [InlineData(MoveProblems.DiskIsRecording, MoveHold.Recording)]
    [InlineData(SessionRefusalTitles.RecordingInProgress, MoveHold.Recording)]
    [InlineData(MoveStates.Stopped, MoveHold.Recording)]
    [InlineData(null, MoveHold.Recording)]
    public void ARowPutBackSaysWhatItWaitsFor(string? reason, MoveHold hold)
        => Assert.Equal(hold, MoveReadings.WhatHoldsIt(new CopyReading(CopyStanding.ToWait, reason)));

    [Fact(DisplayName = "a word of the driver longer than the table keeps is cut, and an empty one becomes the plain word for a refusal")]
    public void AReasonFitsTheTable()
    {
        string tooLong = new('x', RecordingMove.MaxReasonLength + 10);

        Assert.Equal(RecordingMove.MaxReasonLength, MoveReadings.OfAStart(Refused<RecordingMoveDto>(tooLong)).Reason!.Length);
        Assert.Equal(SessionRefusalTitles.Refused, MoveReadings.OfAStart(Refused<RecordingMoveDto>(" ")).Reason);
    }

    private static RecordingMoveDto Answer(string state, string? problem = null)
        => new()
        {
            RecordingId = Move.RecordingId.Wire,
            From = Move.From.Value,
            To = Move.To.Value,
            BytesTotal = 1_000,
            State = state,
            Problem = problem,
        };

    private static DriverCall<T> Reached<T>(T value) => DriverCall<T>.Reached(value);

    private static DriverCall<T> Refused<T>(string title) => DriverCall<T>.Refused(new DriverProblem(title, []));
}

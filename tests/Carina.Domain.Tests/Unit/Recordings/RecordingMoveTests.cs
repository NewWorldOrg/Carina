using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingMoveTests
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly RecordingId Recording = new(Guid.Parse("0a1b2c3d-0000-4000-8000-000000000001"));

    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    [Fact(DisplayName = "a move that was asked for waits, and keeps the size the recording had when it was asked")]
    public void AMoveThatWasAskedForWaits()
    {
        RecordingMove asked = RecordingMove.Asked(Recording, Primary, Shelf, 1_000, Noon);

        Assert.Equal(
            (Recording, Primary, Shelf, RecordingMoveStep.Waiting, null, 1_000L, Noon, Noon),
            (asked.RecordingId, asked.From, asked.To, asked.Step, asked.Reason, asked.Bytes, asked.AskedAt, asked.ChangedAt));
        Assert.True(asked.IsUnderWay);
        Assert.False(asked.StopAsked);
    }

    [Fact(DisplayName = "a move of a recording still being written is asked for without a size")]
    public void AMoveOfARecordingStillBeingWrittenHasNoSize()
        => Assert.Null(RecordingMove.Asked(Recording, Primary, Shelf, null, Noon).Bytes);

    [Fact(DisplayName = "a move goes from waiting to copying to switched to done, and each step keeps when it was taken")]
    public void AMoveGoesThroughItsSteps()
    {
        RecordingMove copying = RecordingMove.Asked(Recording, Primary, Shelf, 1_000, Noon).Begun(Noon.AddMinutes(1));
        RecordingMove switched = copying.InPlace(Noon.AddMinutes(2));
        RecordingMove done = switched.Finished(Noon.AddMinutes(3));

        Assert.Equal(
            [
                (RecordingMoveStep.Copying, Noon.AddMinutes(1), true),
                (RecordingMoveStep.Switched, Noon.AddMinutes(2), true),
                (RecordingMoveStep.Done, Noon.AddMinutes(3), false),
            ],
            new[] { copying, switched, done }.Select(move => (move.Step, move.ChangedAt, move.IsUnderWay)));
        Assert.All(new[] { copying, switched, done }, move => Assert.Equal(Noon, move.AskedAt));
    }

    [Fact(DisplayName = "a copy that was stopped or whose disk went away waits again, to be copied from the start")]
    public void ACopyThatWasStoppedWaitsAgain()
    {
        RecordingMove again = RecordingMove.Asked(Recording, Primary, Shelf, 1_000, Noon)
            .Begun(Noon.AddMinutes(1))
            .PutBack(Noon.AddMinutes(2));

        Assert.Equal((RecordingMoveStep.Waiting, null, Noon.AddMinutes(2)), (again.Step, again.Reason, again.ChangedAt));
    }

    [Theory(DisplayName = "a move that is given up keeps why, whichever step it had reached")]
    [InlineData(RecordingMoveStep.Waiting)]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public void AMoveGivenUpKeepsWhy(RecordingMoveStep reached)
    {
        RecordingMove failed = At(reached).GivenUp("copyFailed", Noon.AddHours(1));

        Assert.Equal(
            (RecordingMoveStep.Failed, "copyFailed", "copyFailed", false),
            (failed.Step, failed.Reason, failed.WhyItFailed, failed.IsUnderWay));
    }

    [Fact(DisplayName = "a move that has not failed says nothing of why it failed, and a failure always says why")]
    public void OnlyAFailureSaysWhy()
    {
        Assert.Null(At(RecordingMoveStep.Copying).WhyItFailed);
        Assert.Throws<ArgumentException>(() => At(RecordingMoveStep.Copying).GivenUp(" ", Noon));
        Assert.Throws<ArgumentException>(
            () => Rehydrated(RecordingMoveStep.Failed, null));
        Assert.Throws<ArgumentException>(
            () => At(RecordingMoveStep.Copying).GivenUp(new string('x', RecordingMove.MaxReasonLength + 1), Noon));
    }

    [Theory(DisplayName = "a move that is being copied or has been switched remembers that it was told to stop, through a switch too")]
    [InlineData(RecordingMoveStep.Copying)]
    [InlineData(RecordingMoveStep.Switched)]
    public void AMoveRemembersThatItWasToldToStop(RecordingMoveStep reached)
    {
        RecordingMove stopping = At(reached).ToBeStopped(Noon.AddHours(1));

        Assert.True(stopping.StopAsked);
        Assert.Equal(reached, stopping.Step);
        Assert.Null(stopping.WhyItFailed);
        Assert.True(Rehydrated(reached, stopping.Reason).StopAsked);
        Assert.True(reached is RecordingMoveStep.Switched || stopping.InPlace(Noon.AddHours(2)).StopAsked);
    }

    [Fact(DisplayName = "a move that waits for its turn is never told to stop, because it is removed instead")]
    public void AMoveThatWaitsForItsTurnIsNotToldToStop()
        => Assert.Throws<InvalidOperationException>(() => At(RecordingMoveStep.Waiting).ToBeStopped(Noon));

    [Fact(DisplayName = "a move told to stop while it was copied keeps that through being put back to wait and being begun again")]
    public void AMovePutBackRemembersThatItWasToldToStop()
    {
        RecordingMove putBack = At(RecordingMoveStep.Copying).ToBeStopped(Noon.AddHours(1)).PutBack(Noon.AddHours(2));

        Assert.Equal((RecordingMoveStep.Waiting, true, null), (putBack.Step, putBack.StopAsked, putBack.WhyItFailed));
        Assert.True(Rehydrated(RecordingMoveStep.Waiting, putBack.Reason).StopAsked);
        Assert.True(putBack.Begun(Noon.AddHours(3)).StopAsked);
    }

    [Theory(DisplayName = "a step is only taken from the step before it")]
    [InlineData(RecordingMoveStep.Copying, "Begun")]
    [InlineData(RecordingMoveStep.Switched, "Begun")]
    [InlineData(RecordingMoveStep.Done, "Begun")]
    [InlineData(RecordingMoveStep.Failed, "Begun")]
    [InlineData(RecordingMoveStep.Waiting, "PutBack")]
    [InlineData(RecordingMoveStep.Switched, "PutBack")]
    [InlineData(RecordingMoveStep.Waiting, "InPlace")]
    [InlineData(RecordingMoveStep.Switched, "InPlace")]
    [InlineData(RecordingMoveStep.Done, "InPlace")]
    [InlineData(RecordingMoveStep.Waiting, "Finished")]
    [InlineData(RecordingMoveStep.Copying, "Finished")]
    [InlineData(RecordingMoveStep.Failed, "Finished")]
    [InlineData(RecordingMoveStep.Done, "GivenUp")]
    [InlineData(RecordingMoveStep.Failed, "GivenUp")]
    [InlineData(RecordingMoveStep.Done, "ToBeStopped")]
    [InlineData(RecordingMoveStep.Failed, "ToBeStopped")]
    public void AStepIsOnlyTakenFromTheStepBeforeIt(RecordingMoveStep reached, string step)
    {
        RecordingMove move = At(reached);

        Assert.Throws<InvalidOperationException>(() => _ = step switch
        {
            "Begun" => move.Begun(Noon),
            "PutBack" => move.PutBack(Noon),
            "InPlace" => move.InPlace(Noon),
            "Finished" => move.Finished(Noon),
            "GivenUp" => move.GivenUp("copyFailed", Noon),
            _ => move.ToBeStopped(Noon),
        });
    }

    [Fact(DisplayName = "a recording is moved between two different disks, and its size is never below nothing")]
    public void AMoveNamesTwoDisksAndASizeThatCanBe()
    {
        Assert.Throws<ArgumentException>(() => RecordingMove.Asked(Recording, Primary, Primary, 1, Noon));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordingMove.Asked(Recording, Primary, Shelf, -1, Noon));
        Assert.Throws<ArgumentException>(
            () => RecordingMove.Asked(Recording, Primary, Shelf, 1, DateTime.SpecifyKind(Noon, DateTimeKind.Local)));
    }

    [Fact(DisplayName = "while a move is under way it holds the file on both disks and the half-written copy on the disk it goes to")]
    public void AMoveUnderWayHoldsThreeFiles()
    {
        string file = Recording.Wire + ".ts";

        Assert.All(
            new[] { RecordingMoveStep.Waiting, RecordingMoveStep.Copying, RecordingMoveStep.Switched },
            reached => Assert.Equal(
                [(Primary, file), (Shelf, file), (Shelf, ".carina-moving." + file)],
                At(reached).FilesHeld));
        Assert.Empty(At(RecordingMoveStep.Done).FilesHeld);
        Assert.Empty(At(RecordingMoveStep.Failed).FilesHeld);
    }

    [Theory(DisplayName = "a step is written to the table under the word the design gives it and read back from that word")]
    [InlineData(RecordingMoveStep.Waiting, "waiting")]
    [InlineData(RecordingMoveStep.Copying, "copying")]
    [InlineData(RecordingMoveStep.Switched, "switched")]
    [InlineData(RecordingMoveStep.Done, "done")]
    [InlineData(RecordingMoveStep.Failed, "failed")]
    public void AStepIsWrittenUnderItsWord(RecordingMoveStep step, string word)
    {
        Assert.Equal(word, RecordingMoveSteps.Word(step));
        Assert.Equal(step, RecordingMoveSteps.Read(word));
        Assert.Contains(word, RecordingMoveSteps.Words);
    }

    [Fact]
    public void AWordThatIsNoStepIsRefused()
    {
        Assert.Throws<ArgumentException>(() => RecordingMoveSteps.Read("moving"));
        Assert.Equal(Enum.GetValues<RecordingMoveStep>().Length, RecordingMoveSteps.Words.Count);
    }

    private static RecordingMove At(RecordingMoveStep reached)
        => Rehydrated(reached, reached is RecordingMoveStep.Failed ? "mismatch" : null);

    private static RecordingMove Rehydrated(RecordingMoveStep reached, string? reason)
        => RecordingMove.Rehydrate(Recording, Primary, Shelf, reached, reason, 1_000, Noon, Noon);
}

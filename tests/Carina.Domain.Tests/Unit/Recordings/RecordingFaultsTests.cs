using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingFaultsTests
{
    [Fact]
    public void ADiskThatFilledUnderAFileWithSomethingInItNamesTheDiskAlone()
        => Assert.Equal([RecordingFault.DiskExhausted], RecordingFaults.OfAFullDisk(4_096_000));

    [Fact]
    public void ADiskThatFilledUnderAFileThatCouldNotBeWeighedSaysTheSizeWasNotObserved()
        => Assert.Equal(
            [RecordingFault.DiskExhausted, RecordingFault.SizeUnobserved],
            RecordingFaults.OfAFullDisk(null));

    [Fact]
    public void ADiskThatFilledBeforeAnythingLandedSaysNothingLanded()
        => Assert.Equal(
            [RecordingFault.DiskExhausted, RecordingFault.NothingLanded],
            RecordingFaults.OfAFullDisk(0));

    [Fact]
    public void ARecordingTruncatedWithNothingButTheStopByHandWasCutShortOnlyByHand()
        => Assert.True(RecordingFaults.CutShortOnlyByHand(RecordingOutcome.Truncated, [RecordingFault.StoppedByHand]));

    [Theory]
    [InlineData(RecordingFault.ShortOfTheWindow)]
    [InlineData(RecordingFault.DriverLost)]
    [InlineData(RecordingFault.LeftRunningUnwatched)]
    public void ARecordingStoppedByHandAndCutShortByAnythingElseWasNotCutShortOnlyByHand(RecordingFault another)
        => Assert.False(
            RecordingFaults.CutShortOnlyByHand(RecordingOutcome.Truncated, [RecordingFault.StoppedByHand, another]));

    [Fact]
    public void ARecordingTruncatedWithNothingNotedAgainstItWasNotCutShortOnlyByHand()
        => Assert.False(RecordingFaults.CutShortOnlyByHand(RecordingOutcome.Truncated, []));

    [Theory]
    [InlineData(RecordingOutcome.Complete)]
    [InlineData(RecordingOutcome.Failed)]
    [InlineData(null)]
    public void ARecordingStoppedByHandThatDidNotEndTruncatedWasNotCutShortOnlyByHand(RecordingOutcome? outcome)
        => Assert.False(RecordingFaults.CutShortOnlyByHand(outcome, [RecordingFault.StoppedByHand]));

    [Fact(DisplayName = "a write that failed while a recording ran breaks the recording, as a lost driver does")]
    public void AWriteThatFailedBreaksARecording()
        => Assert.Contains(RecordingFault.StorageUnavailable, RecordingFaults.ThatCanInterrupt);

    [Fact(DisplayName = "a write that failed is not a fault of the tuner")]
    public void AWriteThatFailedIsNotAFaultOfTheTuner()
        => Assert.DoesNotContain(RecordingFault.StorageUnavailable, RecordingFaults.ThatReachedTheTuner);

    [Fact(DisplayName = "that the fixed disk was not used breaks nothing and says only where the recording went")]
    public void ThatTheFixedDiskWasNotUsedSaysOnlyWhereTheRecordingWent()
    {
        Assert.Equal([RecordingFault.FixedDiskNotUsed], RecordingFaults.ThatExplainTheDisk);
        Assert.DoesNotContain(RecordingFault.FixedDiskNotUsed, RecordingFaults.ThatCanInterrupt);
        Assert.DoesNotContain(RecordingFault.FixedDiskNotUsed, RecordingFaults.ThatReachedTheTuner);
    }

    [Fact(DisplayName = "a recording stopped by hand on a disk other than the fixed one was still cut short only by hand")]
    public void ARecordingStoppedByHandOnAnotherDiskThanTheFixedOneWasStillCutShortOnlyByHand()
    {
        Assert.True(
            RecordingFaults.CutShortOnlyByHand(
                RecordingOutcome.Truncated,
                [RecordingFault.FixedDiskNotUsed, RecordingFault.StoppedByHand]));
        Assert.False(RecordingFaults.CutShortOnlyByHand(RecordingOutcome.Truncated, [RecordingFault.FixedDiskNotUsed]));
        Assert.False(
            RecordingFaults.CutShortOnlyByHand(
                RecordingOutcome.Truncated,
                [RecordingFault.FixedDiskNotUsed, RecordingFault.StoppedByHand, RecordingFault.ShortOfTheWindow]));
    }
}

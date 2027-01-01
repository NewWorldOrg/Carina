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

    [Fact(DisplayName = "5.2: that the fixed disk was not used breaks nothing, says only where the recording went, and is one fault for each thing that kept the recording off it")]
    public void ThatTheFixedDiskWasNotUsedSaysOnlyWhereTheRecordingWent()
    {
        Assert.Equal(
            [
                RecordingFault.FixedDiskNotFound,
                RecordingFault.FixedDiskUnmeasured,
                RecordingFault.FixedDiskNotWritable,
                RecordingFault.FixedDiskShortOfRoom,
            ],
            RecordingFaults.ThatExplainTheDisk);
        Assert.Empty(RecordingFaults.ThatExplainTheDisk.Intersect(RecordingFaults.ThatCanInterrupt));
        Assert.Empty(RecordingFaults.ThatExplainTheDisk.Intersect(RecordingFaults.ThatReachedTheTuner));
    }

    [Theory(DisplayName = "5.2: what kept a recording off the fixed disk — not found, not measured, not writable, short of room — is kept as a fault of its own")]
    [InlineData(DiskPassedOver.NotFound, RecordingFault.FixedDiskNotFound)]
    [InlineData(DiskPassedOver.Unmeasured, RecordingFault.FixedDiskUnmeasured)]
    [InlineData(DiskPassedOver.NotWritable, RecordingFault.FixedDiskNotWritable)]
    [InlineData(DiskPassedOver.ShortOfRoom, RecordingFault.FixedDiskShortOfRoom)]
    public void WhatKeptARecordingOffTheFixedDiskIsAFaultOfItsOwn(DiskPassedOver because, RecordingFault kept)
        => Assert.Equal(kept, RecordingFaults.OfTheFixedDiskPassedOver(because));

    [Fact(DisplayName = "5.2: every way a disk is passed over has its fault, and something that is no way of passing a disk over has none")]
    public void EveryWayADiskIsPassedOverHasItsFault()
    {
        Assert.Equal(
            RecordingFaults.ThatExplainTheDisk,
            Enum.GetValues<DiskPassedOver>().Select(RecordingFaults.OfTheFixedDiskPassedOver));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordingFaults.OfTheFixedDiskPassedOver((DiskPassedOver)99));
    }

    [Theory(DisplayName = "a recording stopped by hand on a disk other than the fixed one was still cut short only by hand")]
    [InlineData(RecordingFault.FixedDiskNotFound)]
    [InlineData(RecordingFault.FixedDiskUnmeasured)]
    [InlineData(RecordingFault.FixedDiskNotWritable)]
    [InlineData(RecordingFault.FixedDiskShortOfRoom)]
    public void ARecordingStoppedByHandOnAnotherDiskThanTheFixedOneWasStillCutShortOnlyByHand(RecordingFault offTheFixedDisk)
    {
        Assert.True(
            RecordingFaults.CutShortOnlyByHand(
                RecordingOutcome.Truncated,
                [offTheFixedDisk, RecordingFault.StoppedByHand]));
        Assert.False(RecordingFaults.CutShortOnlyByHand(RecordingOutcome.Truncated, [offTheFixedDisk]));
        Assert.False(
            RecordingFaults.CutShortOnlyByHand(
                RecordingOutcome.Truncated,
                [offTheFixedDisk, RecordingFault.StoppedByHand, RecordingFault.ShortOfTheWindow]));
    }
}

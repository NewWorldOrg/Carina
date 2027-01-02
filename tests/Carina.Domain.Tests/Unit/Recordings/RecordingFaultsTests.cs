using Carina.Domain.Quality;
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

    [Fact(DisplayName = "the size of a recording that ended without its file being weighed is not known, whatever number its row holds in its place")]
    public void TheSizeOfARecordingThatEndedUnweighedIsNotKnown()
    {
        OutcomeDetail unobserved = RecordingFactory.Fault(RecordingFault.SizeUnobserved);

        Assert.Null(RecordingFaults.SizeAsWeighed(0, [unobserved]));
        Assert.Null(RecordingFaults.SizeAsWeighed(0, [RecordingFactory.Fault(RecordingFault.DiskExhausted), unobserved]));
        Assert.Equal(0, RecordingFaults.SizeAsWeighed(0, [RecordingFactory.Fault(RecordingFault.NothingLanded)]));
        Assert.Equal(4_096_000, RecordingFaults.SizeAsWeighed(4_096_000, []));
        Assert.Null(RecordingFaults.SizeAsWeighed(null, []));
    }

    [Fact(DisplayName = "every way a recording ends without its file being weighed leaves a row that holds nothing for the size and is read as a size not known")]
    public void EveryWayARecordingEndsUnweighedLeavesASizeReadAsNotKnown()
    {
        DateTime at = RecordingFactory.Now.AddMinutes(30);
        QualityBands bands = QualityThresholdStanding.Bands(QualityThresholdStanding.Over([], RecordingFactory.Now));
        Recording onAFullDisk = RecordingFactory.Started();
        Recording leftBehind = RecordingFactory.Started();
        Recording concluded = RecordingFactory.Started();

        onAFullDisk.FailOnAFullDisk(null, at);
        leftBehind.SettleOnWhatWasLeft(false, null, bands, at);
        concluded.Conclude(null, ExpectedBitrate.Terrestrial, bands, at);

        Assert.All(
            [onAFullDisk, leftBehind, concluded],
            ended => Assert.Equal(
                (0L, null),
                (ended.FileSizeObserved, RecordingFaults.SizeAsWeighed(ended.FileSizeObserved, ended.OutcomeDetail))));
    }

    [Fact(DisplayName = "a write that failed while a recording ran breaks the recording, as a lost driver does")]
    public void AWriteThatFailedBreaksARecording()
        => Assert.Contains(RecordingFault.StorageUnavailable, RecordingFaults.ThatCanInterrupt);

    [Fact(DisplayName = "BR-KD-010: a disk the precheck could not confirm stands where a disk it found short stands: it is no fault of the tuner, it says nothing about the fixed disk, and a recording stopped by hand that carries it was not cut short only by hand")]
    public void ADiskThePrecheckCouldNotConfirmStandsWhereADiskFoundShortStands()
    {
        Assert.All(
            [RecordingFault.RefusedByDiskPrecheck, RecordingFault.UnconfirmedByDiskPrecheck],
            ofThePrecheck =>
            {
                Assert.Contains(ofThePrecheck, RecordingFaults.ThatCanInterrupt);
                Assert.DoesNotContain(ofThePrecheck, RecordingFaults.ThatReachedTheTuner);
                Assert.DoesNotContain(ofThePrecheck, RecordingFaults.ThatExplainTheDisk);
                Assert.False(RecordingFaults.CutShortOnlyByHand(
                    RecordingOutcome.Truncated,
                    [ofThePrecheck, RecordingFault.StoppedByHand]));
            });
    }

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
                RecordingFault.FixedDiskStartUnanswered,
            ],
            RecordingFaults.ThatExplainTheDisk);
        Assert.Empty(RecordingFaults.ThatExplainTheDisk.Intersect(RecordingFaults.ThatCanInterrupt));
        Assert.Empty(RecordingFaults.ThatExplainTheDisk.Intersect(RecordingFaults.ThatReachedTheTuner));
    }

    [Theory(DisplayName = "5.2: what kept a recording off the fixed disk — not found, not measured, not writable, short of room, a start nothing answered — is kept as a fault of its own")]
    [InlineData(DiskPassedOver.NotFound, RecordingFault.FixedDiskNotFound)]
    [InlineData(DiskPassedOver.Unmeasured, RecordingFault.FixedDiskUnmeasured)]
    [InlineData(DiskPassedOver.NotWritable, RecordingFault.FixedDiskNotWritable)]
    [InlineData(DiskPassedOver.ShortOfRoom, RecordingFault.FixedDiskShortOfRoom)]
    [InlineData(DiskPassedOver.StartUnanswered, RecordingFault.FixedDiskStartUnanswered)]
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
    [InlineData(RecordingFault.FixedDiskStartUnanswered)]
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

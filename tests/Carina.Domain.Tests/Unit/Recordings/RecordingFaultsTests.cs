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
}

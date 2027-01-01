using Carina.Domain.Driver;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingStartReadingTests
{
    [Theory(DisplayName = "a start refused because the driver does not know the disk or cannot write to it is read as that disk not being available now")]
    [InlineData(SessionRefusalTitles.UnknownOutputRoot, DiskPassedOver.NotFound)]
    [InlineData(SessionRefusalTitles.OutputUnavailable, DiskPassedOver.NotWritable)]
    public void ARefusalAboutTheDiskIsReadAsTheDiskNotBeingAvailable(string title, DiskPassedOver expected)
    {
        DriverProblem problem = new(title, []);

        Assert.Equal(expected, RecordingStartReading.DiskThatWouldNotTakeIt(problem));
        Assert.Null(RecordingStartReading.Of(problem));
    }

    [Theory(DisplayName = "a refusal about the tuner, a full disk, or nothing said at all is not read as a disk to change")]
    [InlineData(SessionRefusalTitles.NoLock)]
    [InlineData(SessionRefusalTitles.NoDeviceFree)]
    [InlineData(SessionRefusalTitles.DeviceBusy)]
    [InlineData(SessionRefusalTitles.DiskFull)]
    [InlineData(SessionRefusalTitles.Draining)]
    public void ARefusalThatIsNotAboutWhereTheFileGoesIsNotADiskToChange(string title)
        => Assert.Null(RecordingStartReading.DiskThatWouldNotTakeIt(new DriverProblem(title, [])));

    [Fact(DisplayName = "an answer that carries no problem names no disk to change")]
    public void AnAnswerWithNoProblemNamesNoDiskToChange()
        => Assert.Null(RecordingStartReading.DiskThatWouldNotTakeIt(null));

    [Fact(DisplayName = "a start the tuner would not tune and one no tuner was free for are still read as they were")]
    public void TheTunerRefusalsAreStillReadAsTheyWere()
    {
        Assert.Equal(
            RecordingFault.TuneFailed,
            RecordingStartReading.Of(new DriverProblem(SessionRefusalTitles.NoLock, []))?.Fault);
        Assert.Same(
            RecordingStartFailure.NoTunerWasFree,
            RecordingStartReading.Of(new DriverProblem(SessionRefusalTitles.NoDeviceFree, [])));
    }
}

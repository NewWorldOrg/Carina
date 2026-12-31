using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class FileWeighingTests
{
    [Fact(DisplayName = "a file that was read carries its bytes, and one that is not there carries none: both are answers")]
    public void AFileThatWasReadAndOneThatIsNotThereAreBothAnswers()
    {
        Assert.Equal((564L, false), (FileWeighing.Of(564).Bytes, FileWeighing.Of(564).IsUnanswered));
        Assert.Equal((0L, false), (FileWeighing.Of(0).Bytes, FileWeighing.Of(0).IsUnanswered));
        Assert.Equal((null, false), (FileWeighing.Of(null).Bytes, FileWeighing.Of(null).IsUnanswered));
    }

    [Fact(DisplayName = "a read that did not come back in time is told apart from a file that is not there")]
    public void AReadThatDidNotComeBackIsToldApartFromAFileThatIsNotThere()
    {
        Assert.True(FileWeighing.Unanswered.IsUnanswered);
        Assert.Null(FileWeighing.Unanswered.Bytes);
        Assert.NotEqual(FileWeighing.Of(null), FileWeighing.Unanswered);
    }

    [Fact(DisplayName = "a file of fewer than no bytes is refused")]
    public void AFileOfFewerThanNoBytesIsRefused()
        => Assert.Throws<ArgumentOutOfRangeException>(() => FileWeighing.Of(-1));
}

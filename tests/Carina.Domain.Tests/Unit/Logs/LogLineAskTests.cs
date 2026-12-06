using Carina.Domain.Logs;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineAskTests
{
    private static readonly LogLineFilter Everything = new();

    [Fact(DisplayName = "FR-004: a page holds 50 lines unless told otherwise")]
    public void APageHoldsFiftyLinesUnlessToldOtherwise()
    {
        Assert.Equal(50, LogLineAsk.For(Everything, null, null, null)!.Limit);
    }

    [Fact(DisplayName = "FR-004: a page of more than 200 lines is cut down to 200")]
    public void APageOfMoreThanTwoHundredLinesIsCutDown()
    {
        Assert.Equal((200, 7), (LogLineAsk.For(Everything, null, null, 201)!.Limit, LogLineAsk.For(Everything, null, null, 7)!.Limit));
    }

    [Theory(DisplayName = "FR-004: a page is asked for with an id of a line kept and a size of at least one")]
    [InlineData(0L, null, null)]
    [InlineData(null, -1L, null)]
    [InlineData(null, null, 0)]
    public void APageIsAskedForWithAnIdOfALineKept(long? before, long? after, int? limit)
    {
        Assert.Null(LogLineAsk.For(Everything, before, after, limit));
    }

    [Fact(DisplayName = "FR-004: a page may be asked for after the line before every line")]
    public void APageMayBeAskedForAfterTheLineBeforeEveryLine()
    {
        Assert.Equal(0L, LogLineAsk.For(Everything, null, 0, null)!.After);
    }
}

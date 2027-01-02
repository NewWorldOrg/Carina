using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingDisposalsTests
{
    private readonly RecordingDisposals disposals = new();

    [Fact(DisplayName = "1.5: a recording is being thrown away from the moment its throwing away begins until it is ended, and no other recording is")]
    public void ARecordingIsBeingThrownAwayFromItsBeginningToItsEnd()
    {
        RecordingId thrown = RecordingId.New();
        RecordingId beside = RecordingId.New();

        Assert.False(disposals.IsUnderWay(thrown));

        IDisposable? held = disposals.Begin(thrown);

        Assert.NotNull(held);
        Assert.True(disposals.IsUnderWay(thrown));
        Assert.False(disposals.IsUnderWay(beside));

        held.Dispose();

        Assert.False(disposals.IsUnderWay(thrown));
    }

    [Fact(DisplayName = "1.5: a recording already being thrown away is not begun a second time, and another recording is begun beside it")]
    public void ARecordingAlreadyBeingThrownAwayIsNotBegunTwice()
    {
        RecordingId thrown = RecordingId.New();
        using IDisposable? first = disposals.Begin(thrown);

        Assert.Null(disposals.Begin(thrown));

        using IDisposable? beside = disposals.Begin(RecordingId.New());

        Assert.NotNull(beside);
    }

    [Fact(DisplayName = "1.5: ending the same throwing away twice ends it once, so it never ends the one that began after it")]
    public void EndingTwiceNeverEndsTheOneThatBeganAfter()
    {
        RecordingId thrown = RecordingId.New();
        IDisposable? first = disposals.Begin(thrown);
        first?.Dispose();
        using IDisposable? second = disposals.Begin(thrown);

        first?.Dispose();

        Assert.NotNull(second);
        Assert.True(disposals.IsUnderWay(thrown));
    }
}

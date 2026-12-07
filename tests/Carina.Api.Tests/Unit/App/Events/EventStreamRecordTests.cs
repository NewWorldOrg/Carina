using Carina.Api.Events;
using Carina.Api.Tests.Support;
using Carina.Domain.Base;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Unit.App.Events;

[Trait("Category", "Unit")]
public sealed class EventStreamRecordTests
{
    private readonly RecordedStartup said = new();

    [Fact]
    public void ListenersTurnedAwayLeaveOneWarningWhenItBeginsAndOneLineWhenOneIsSeatedAgain()
    {
        EventStreamRecord record = Record();

        record.ListenerTurnedAway(16);
        record.ListenerTurnedAway(16);
        record.ListenerTurnedAway(16);

        SaidLine began = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, began.Level);
        Assert.StartsWith("All 16 signal listeners are taken", began.Text, StringComparison.Ordinal);
        Assert.Equal("16", began.Only("Limit"));

        record.ListenerSeated();
        record.ListenerSeated();

        Assert.Equal(2, said.Everything.Count);
        Assert.Equal(LogLevel.Information, said.Everything[1].Level);
        Assert.Equal("3", said.Everything[1].Only("TurnedAway"));
    }

    [Fact]
    public void AListenerSeatedWhileNoneWasTurnedAwayLeavesNoLine()
    {
        Record().ListenerSeated();

        Assert.Empty(said.Everything);
    }

    [Fact]
    public void ReadersTurnedAwayLeaveOneWarningWhenItBeginsAndOneLineWhenOneIsSeatedAgain()
    {
        EventStreamRecord record = Record();

        record.ReaderTurnedAway(2);
        record.ReaderTurnedAway(2);

        SaidLine began = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, began.Level);
        Assert.StartsWith("All 2 bulk programme feed readers are taken", began.Text, StringComparison.Ordinal);

        record.ReaderSeated();
        record.ReaderSeated();

        Assert.Equal(2, said.Everything.Count);
        Assert.Equal(LogLevel.Information, said.Everything[1].Level);
        Assert.Equal("2", said.Everything[1].Only("TurnedAway"));
    }

    [Fact]
    public void AFeedThatStopsShortLeavesOneWarningCarryingWhatWasThrownAndOneLineWhenItIsReadInTimeAgain()
    {
        EventStreamRecord record = Record();
        ReadTookTooLongException thrown = new(TimeSpan.FromSeconds(20));

        record.FeedStoppedShort(TimeSpan.FromSeconds(20), thrown);
        record.FeedStoppedShort(TimeSpan.FromSeconds(20), thrown);

        SaidLine began = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, began.Level);
        Assert.Equal("20", began.Only("StatementTimeoutSeconds"));
        Assert.Contains(nameof(ReadTookTooLongException), began.Thrown, StringComparison.Ordinal);

        record.FeedRead();
        record.FeedRead();

        Assert.Equal(2, said.Everything.Count);
        Assert.Equal(LogLevel.Information, said.Everything[1].Level);
        Assert.Equal("2", said.Everything[1].Only("StoppedShort"));
    }

    private EventStreamRecord Record() => new(said.For<EventStreamRecord>());
}

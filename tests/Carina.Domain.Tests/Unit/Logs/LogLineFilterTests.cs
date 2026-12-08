using Carina.Domain.Logs;
using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineFilterTests
{
    [Fact(DisplayName = "FR-004: choosing errors keeps the error and critical lines")]
    public void ChoosingErrorsKeepsTheErrorAndCriticalLines()
    {
        Assert.Equal(
            [LogLevel.Error, LogLevel.Critical],
            new LogLineFilter { Levels = [LogLevelChoice.Error] }.LevelsKept());
    }

    [Fact(DisplayName = "FR-004: each level chosen is kept once")]
    public void EachLevelChosenIsKeptOnce()
    {
        Assert.Equal(
            [LogLevel.Information, LogLevel.Warning],
            new LogLineFilter { Levels = [LogLevelChoice.Warning, LogLevelChoice.Information, LogLevelChoice.Warning] }.LevelsKept());
    }

    [Fact(DisplayName = "FR-004: choosing no level keeps every level")]
    public void ChoosingNoLevelKeepsEveryLevel()
    {
        Assert.Empty(new LogLineFilter().LevelsKept());
    }

    [Fact(DisplayName = "FR-004: a filter is made from the service, the levels, the text and the recording named, each level once")]
    public void AFilterIsMadeFromWhatIsNamed()
    {
        RecordingId recording = RecordingId.New();

        LogLineFilter filter = LogLineFilter.For(LogSource.Driver, [LogLevelChoice.Error, LogLevelChoice.Error], "tuner", recording, null, null)!;

        Assert.Equal((LogSource.Driver, "tuner", recording), (filter.Source, filter.Text, filter.Recording));
        Assert.Equal([LogLevelChoice.Error], filter.Levels);
    }

    [Fact(DisplayName = "FR-004: an empty text chooses every line")]
    public void AnEmptyTextChoosesEveryLine()
    {
        Assert.Null(LogLineFilter.For(null, null, string.Empty, null, null, null)!.Text);
    }

    [Theory(DisplayName = "FR-004: a service or a level that is not one of those named is refused")]
    [InlineData(0, 1)]
    [InlineData(3, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 4)]
    public void AServiceOrALevelNotNamedIsRefused(int source, int level)
    {
        Assert.Null(LogLineFilter.For((LogSource)source, [(LogLevelChoice)level], null, null, null, null));
    }

    [Fact(DisplayName = "FR-004: a period is kept as its two moments, either of which may be left out")]
    public void APeriodIsKeptAsItsTwoMoments()
    {
        DateTime from = new(2031, 3, 4, 11, 0, 0, DateTimeKind.Utc);
        DateTime to = from.AddHours(1);

        Assert.Equal((from, to), Period(LogLineFilter.For(null, null, null, null, from, to)!));
        Assert.Equal((from, (DateTime?)null), Period(LogLineFilter.For(null, null, null, null, from, null)!));
        Assert.Equal(((DateTime?)null, to), Period(LogLineFilter.For(null, null, null, null, null, to)!));
        Assert.Equal((from, from), Period(LogLineFilter.For(null, null, null, null, from, from)!));
    }

    [Fact(DisplayName = "FR-004: a period that ends before it begins is refused")]
    public void APeriodThatEndsBeforeItBeginsIsRefused()
    {
        DateTime from = new(2031, 3, 4, 11, 0, 0, DateTimeKind.Utc);

        Assert.Null(LogLineFilter.For(null, null, null, null, from, from.AddTicks(-1)));
    }

    private static (DateTime? From, DateTime? To) Period(LogLineFilter filter) => (filter.From, filter.To);
}

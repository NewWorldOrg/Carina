using Carina.Domain.Logs;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogSettingsTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    [Theory(DisplayName = "FR-007: the lines are kept for 7, 30, 90, 180 or 365 days, or without an end")]
    [InlineData(null, true)]
    [InlineData(7, true)]
    [InlineData(30, true)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    [InlineData(365, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(14, false)]
    [InlineData(366, false)]
    [InlineData(-7, false)]
    public void TheLinesAreKeptForOneOfTheOfferedSpans(int? days, bool offered)
    {
        Assert.Equal(offered, LogSettings.Offers(days));
    }

    [Fact(DisplayName = "FR-007: a span that is not offered is not kept as the settings")]
    public void ASpanThatIsNotOfferedIsNotKept()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LogSettings.Set(14));
        Assert.Throws<ArgumentOutOfRangeException>(() => LogSettings.Rehydrate(LogSettings.TheOnlyRow, 0, null, 0, null, 0));
    }

    [Fact(DisplayName = "FR-007: the settings are one row")]
    public void TheSettingsAreOneRow()
    {
        Assert.Equal(LogSettings.TheOnlyRow, LogSettings.Set(30).Id);
        Assert.Throws<ArgumentOutOfRangeException>(() => LogSettings.Rehydrate(2, 30, null, 0, null, 0));
    }

    [Fact(DisplayName = "FR-007: with no row held the lines are kept without an end")]
    public void WithNoRowHeldTheLinesAreKeptWithoutAnEnd()
    {
        Assert.Null(LogSettings.RetentionDaysOver(null));
        Assert.Equal(90, LogSettings.RetentionDaysOver(LogSettings.Set(90)));
    }

    [Fact(DisplayName = "FR-007: a line older than the days kept is forgotten, and kept without an end nothing is")]
    public void ALineOlderThanTheDaysKeptIsForgotten()
    {
        Assert.Equal(Noon.AddDays(-30), LogSettings.Set(30).ForgetsBefore(Noon));
        Assert.Null(LogSettings.Set(null).ForgetsBefore(Noon));
    }

    [Theory(DisplayName = "FR-007: the span is shortened when it ends where it did not or ends sooner than it did")]
    [InlineData(null, 7, true)]
    [InlineData(null, 365, true)]
    [InlineData(30, 7, true)]
    [InlineData(365, 180, true)]
    [InlineData(30, 30, false)]
    [InlineData(7, 30, false)]
    [InlineData(30, null, false)]
    [InlineData(null, null, false)]
    public void TheSpanIsShortenedWhenItEndsSooner(int? before, int? after, bool shortened)
    {
        Assert.Equal(shortened, LogSettings.Set(after).KeepsLessThan(LogSettings.Set(before)));
    }

    [Fact(DisplayName = "FR-007: a span set where no row was held is shortened only when it has an end")]
    public void ASpanSetWhereNoRowWasHeldIsShortenedOnlyWhenItHasAnEnd()
    {
        Assert.True(LogSettings.Set(365).KeepsLessThan(null));
        Assert.False(LogSettings.Set(null).KeepsLessThan(null));
    }

    [Fact(DisplayName = "FR-002: with no row held the driver's lines are read from the start of whatever boot it is on")]
    public void WithNoRowHeldTheDriverIsReadFromTheStart()
    {
        Assert.Equal(DriverLogPosition.Start, LogSettings.DriverPositionOver(null));
        Assert.Equal(new DriverLogPosition(null, 0), LogSettings.DriverPositionOver(LogSettings.Set(30)));
        Assert.Equal(
            new DriverLogPosition("boot-a", 42),
            LogSettings.DriverPositionOver(LogSettings.Rehydrate(LogSettings.TheOnlyRow, 30, "boot-a", 42, null, 0)));
    }

    [Fact(DisplayName = "FR-002: where an earlier boot was read up to is held apart from where the current boot was")]
    public void WhereAnEarlierBootWasReadUpToIsHeldApart()
    {
        LogSettings held = LogSettings.Rehydrate(LogSettings.TheOnlyRow, 30, "boot-c", 42, "boot-a", 7);

        Assert.Equal(DriverLogPosition.Start, LogSettings.DriverEarlierPositionOver(null));
        Assert.Equal(DriverLogPosition.Start, LogSettings.DriverEarlierPositionOver(LogSettings.Set(30)));
        Assert.Equal(
            (new DriverLogPosition("boot-c", 42), new DriverLogPosition("boot-a", 7)),
            (LogSettings.DriverPositionOver(held), LogSettings.DriverEarlierPositionOver(held)));
    }

    [Fact(DisplayName = "FR-002: the line the driver was read up to is never before its first")]
    public void TheLineReadUpToIsNeverBeforeTheFirst()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LogSettings.Rehydrate(LogSettings.TheOnlyRow, null, "boot-a", -1, null, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => LogSettings.Rehydrate(LogSettings.TheOnlyRow, null, null, 0, "boot-a", -1));
    }
}

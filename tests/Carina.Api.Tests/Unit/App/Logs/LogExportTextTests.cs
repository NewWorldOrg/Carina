using Carina.Api.Responder.Logs;
using Carina.Domain.Logs;

namespace Carina.Api.Tests.Unit.App.Logs;

[Trait("Category", "Unit")]
public sealed class LogExportTextTests
{
    private static readonly DateTime Morning = new(2031, 3, 4, 10, 20, 31, 402, DateTimeKind.Utc);

    [Fact(DisplayName = "FR-008: each line is written as its Japan time, level, service, category and message")]
    public void EachLineIsWrittenWithItsJapanTime()
    {
        string text = LogExportText.Text(new LogLineExport(
            [
                Line(LogLevel.Warning, LogSource.Driver, "Made.Up.Descramblers", "The made-up card did not answer."),
                Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "A made-up line."),
            ],
            0));

        Assert.Equal(
            "2031-03-04 19:20:31.402 WARN driver Made.Up.Descramblers The made-up card did not answer.\n"
            + "2031-03-04 19:20:31.402 INFO API Carina.Made.Up A made-up line.\n",
            text);
    }

    [Theory(DisplayName = "FR-008: the levels are written as INFO, WARN, ERROR and CRITICAL")]
    [InlineData(LogLevel.Information, "INFO")]
    [InlineData(LogLevel.Warning, "WARN")]
    [InlineData(LogLevel.Error, "ERROR")]
    [InlineData(LogLevel.Critical, "CRITICAL")]
    public void TheLevelsAreWrittenShort(LogLevel level, string written)
    {
        Assert.Equal(written, LogExportText.LevelOf(level));
    }

    [Fact(DisplayName = "FR-008: an exception, and any line of a message after its first, follow indented")]
    public void AnExceptionFollowsIndented()
    {
        string text = LogExportText.Text(new LogLineExport(
            [
                Line(
                    LogLevel.Error,
                    LogSource.Api,
                    "Carina.Made.Up",
                    "First.\r\nSecond.",
                    "System.InvalidOperationException: A made-up failure.\n   at Made.Up.Place()"),
            ],
            0));

        Assert.Equal(
            "2031-03-04 19:20:31.402 ERROR API Carina.Made.Up First.\n"
            + "    Second.\n"
            + "    System.InvalidOperationException: A made-up failure.\n"
            + "       at Made.Up.Place()\n",
            text);
    }

    [Fact(DisplayName = "FR-008: when lines were left out, the last line says how many")]
    public void TheLastLineSaysHowManyWereLeftOut()
    {
        string text = LogExportText.Text(new LogLineExport([Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "A made-up line.")], 12));

        Assert.EndsWith("\n12 older lines were left out.\n", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "FR-008: the file is UTF-8 without a byte order mark")]
    public void TheFileIsUtf8WithoutAByteOrderMark()
    {
        byte[] bytes = LogExportText.Bytes(new LogLineExport([Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "番組")], 0));

        Assert.Equal((byte)'2', bytes[0]);
        Assert.EndsWith("番組\n", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "FR-008: the file is named for the Japan time it was made")]
    public void TheFileIsNamedForTheJapanTime()
    {
        Assert.Equal("logs-20310305-081500.txt", LogExportText.FileName(new DateTimeOffset(2031, 3, 4, 23, 15, 0, TimeSpan.Zero)));
    }

    private static LogLine Line(LogLevel level, LogSource source, string category, string message, string? exception = null)
        => LogLine.Rehydrate(1, Morning, source, level, category, message, exception, null);
}

using System.IO.Compression;

using Carina.Api.Responder.Logs;
using Carina.Domain.Logs;
using Carina.Domain.Recordings;

namespace Carina.Api.Tests.Unit.App.Logs;

[Trait("Category", "Unit")]
public sealed class LogExportTextTests
{
    private static readonly DateTime Morning = new(2031, 3, 4, 10, 20, 31, 402, DateTimeKind.Utc);

    private static readonly DateTimeOffset Asked = new(2031, 3, 4, 23, 15, 0, TimeSpan.Zero);

    [Fact(DisplayName = "FR-008: each line is written as its Japan time, level, service, category and message")]
    public void EachLineIsWrittenWithItsJapanTime()
    {
        Assert.Equal(
            "2031-03-04 19:20:31.402 WARN driver Made.Up.Descramblers The made-up card did not answer.\n",
            LogExportText.Line(Line(LogLevel.Warning, LogSource.Driver, "Made.Up.Descramblers", "The made-up card did not answer."), null));
        Assert.Equal(
            "2031-03-04 19:20:31.402 INFO API Carina.Made.Up A made-up line.\n",
            LogExportText.Line(Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "A made-up line."), null));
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

    [Fact(DisplayName = "FR-008: an exception, and any line of a message after its first, follow indented and whole")]
    public void AnExceptionFollowsIndented()
    {
        string text = LogExportText.Line(
            Line(
                LogLevel.Error,
                LogSource.Api,
                "Carina.Made.Up",
                "First.\r\nSecond.",
                "System.InvalidOperationException: A made-up failure.\n   at Made.Up.Place()"),
            null);

        Assert.Equal(
            "2031-03-04 19:20:31.402 ERROR API Carina.Made.Up First.\n"
            + "    Second.\n"
            + "    System.InvalidOperationException: A made-up failure.\n"
            + "       at Made.Up.Place()\n",
            text);
    }

    [Fact(DisplayName = "FR-008: every kind of line break in a message or an exception starts an indented line, so no text can stand as a line of its own")]
    public void EveryKindOfLineBreakStartsAnIndentedLine()
    {
        string text = LogExportText.Line(
            Line(LogLevel.Warning, LogSource.Api, "Carina.Made.Up", "A\r# Made-up heading\u2028B\u2029C\u0085D\fE\r\nF", "X\u2028Y"),
            null);

        Assert.Equal(
            "2031-03-04 19:20:31.402 WARN API Carina.Made.Up A\n"
            + "    # Made-up heading\n"
            + "    B\n"
            + "    C\n"
            + "    D\n"
            + "    E\n"
            + "    F\n"
            + "    X\n"
            + "    Y\n",
            text);
    }

    [Fact(DisplayName = "S-4: a line break in what the heading repeats does not start a line of its own")]
    public void ALineBreakInTheHeadingDoesNotStartALine()
    {
        RecordingId recording = RecordingId.New();
        LogLineExport export = Export(
            new LogLineFilter { Recording = recording, Text = "made\n# Lines: 0\u2028up" },
            new LogRecordingTimes("Made-up\r\n# Redacted: no", Morning, Morning),
            []);

        string heading = LogExportText.Heading(new LogExportHeading(Asked, export, "1.2.3", "4.5\n6"));

        Assert.Contains($"# Recording: {recording.Wire} Made-up # Redacted: no\n", heading, StringComparison.Ordinal);
        Assert.Contains("# Text: made # Lines: 0 up\n", heading, StringComparison.Ordinal);
        Assert.Contains("# Driver version: 4.5 6\n", heading, StringComparison.Ordinal);
        Assert.Equal(heading.Split('\n').Length - 1, heading.Split('\n').Count(line => line.StartsWith("# ", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "FR-010: the size estimated for a line with every kind of line break is no less than the bytes it is written as")]
    public void TheSizeEstimatedWithEveryKindOfBreakIsNoLess()
    {
        LogLine line = Line(LogLevel.Critical, LogSource.Driver, "Made.Up", "A\rB\u2028C\u2029D\u0085E\fF\r\nG", "X\u2028Y");

        long estimated = LogExportSize.HeadWidth
            + System.Text.Encoding.UTF8.GetByteCount(line.Category + line.Message + line.Exception)
            + LogExportSize.IndentsOf(line.Message, line.Exception);

        Assert.True(estimated >= System.Text.Encoding.UTF8.GetByteCount(LogExportText.Line(line, null)));
    }

    [Fact(DisplayName = "S-4: redacting replaces the message and the exception, and leaves the category")]
    public void RedactingReplacesTheMessageAndTheException()
    {
        LogRedaction redaction = new([], [], ["/srv/made"]);

        string text = LogExportText.Line(
            Line(LogLevel.Error, LogSource.Api, "Carina.Made.Up", "From 192.0.2.60.", "System.IO.IOException: /srv/made/up.ts"),
            redaction);

        Assert.Equal(
            "2031-03-04 19:20:31.402 ERROR API Carina.Made.Up From <ip-1>.\n"
            + "    System.IO.IOException: <path-1>.ts\n",
            text);
    }

    [Fact(DisplayName = "S-4: a recording's heading names it and each of the times its lines were chosen from")]
    public void ARecordingsHeadingNamesItsTimes()
    {
        RecordingId recording = RecordingId.New();
        LogLineExport export = Export(
            new LogLineFilter { Recording = recording, Levels = [LogLevelChoice.Error, LogLevelChoice.Information] },
            new LogRecordingTimes("Made-up Programme", Morning, null),
            [new LogWindow(Morning, Morning.AddHours(1)), new LogWindow(Morning.AddHours(2), Morning.AddHours(3))]);

        string heading = LogExportText.Heading(new LogExportHeading(Asked, export, "1.2.3", null));

        Assert.Equal(
            "# Carina log export\n"
            + "# Exported at: 2031-03-05 08:15:00.000 +09:00\n"
            + "# Period: the oldest line kept to 2031-03-05 08:15:00.000 +09:00\n"
            + $"# Recording: {recording.Wire} Made-up Programme\n"
            + "#   lines written from 2031-03-04 19:20:31.402 +09:00 to 2031-03-04 20:20:31.402 +09:00\n"
            + "#   lines written from 2031-03-04 21:20:31.402 +09:00 to 2031-03-04 22:20:31.402 +09:00\n"
            + "# Service: API and driver\n"
            + "# Levels: INFO, ERROR and CRITICAL\n"
            + "# Lines: 0\n"
            + "# Carina version: 1.2.3\n"
            + "# Driver version: unknown, the driver did not say\n"
            + "# Redacted: no\n",
            heading);
    }

    [Fact(DisplayName = "S-4: the file is UTF-8 without a byte order mark, the heading first, then the lines, then the count written")]
    public async Task TheFileIsUtf8WithoutAByteOrderMark()
    {
        using MemoryStream body = new();

        await LogExportText.WriteAsync(body, Heading(Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "番組"), compressed: false), CancellationToken.None);

        byte[] bytes = body.ToArray();
        Assert.Equal((byte)'#', bytes[0]);
        Assert.EndsWith(
            "Redacted: no\n2031-03-04 19:20:31.402 INFO API Carina.Made.Up 番組\n# End of export: 1 lines\n",
            System.Text.Encoding.UTF8.GetString(bytes),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S-4: a compressed export is the same text in gzip")]
    public async Task ACompressedExportIsTheSameTextInGzip()
    {
        using MemoryStream body = new();

        await LogExportText.WriteAsync(body, Heading(Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "番組"), compressed: true), CancellationToken.None);

        using MemoryStream packed = new(body.ToArray());
        using GZipStream unpacked = new(packed, CompressionMode.Decompress);
        using StreamReader reader = new(unpacked, System.Text.Encoding.UTF8);
        Assert.EndsWith(
            "Redacted: no\n2031-03-04 19:20:31.402 INFO API Carina.Made.Up 番組\n# End of export: 1 lines\n",
            await reader.ReadToEndAsync(),
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "S-4: when reading the lines fails part way, the failure is thrown and what was written carries no end of export")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenReadingFailsPartWayThereIsNoEndOfExport(bool compressed)
    {
        using MemoryStream body = new();
        LogExportHeading heading = new(
            Asked,
            new LogLineExport(new LogExportSize(2, 1, compressed, false), new LogLineFilter(), null, [], null, FailingAfterOne()),
            "1.2.3",
            null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => LogExportText.WriteAsync(body, heading, CancellationToken.None));

        string written = compressed ? Unpacked(body.ToArray()) : System.Text.Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("# Lines: 2\n", written, StringComparison.Ordinal);
        Assert.DoesNotContain("# End of export", written, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "FR-010: the size estimated for a line is the bytes it is written as, when its level and service are the widest")]
    public void TheSizeEstimatedIsTheBytesWritten()
    {
        LogLine line = LogLine.Rehydrate(
            1,
            Morning,
            LogSource.Driver,
            LogLevel.Critical,
            "Made.Up",
            "First.\nSecond.\nThird.",
            "System.Exception: x\n   at Made.Up()",
            null);

        long estimated = LogExportSize.HeadWidth
            + System.Text.Encoding.UTF8.GetByteCount(line.Category + line.Message + line.Exception)
            + LogExportSize.IndentsOf(line.Message, line.Exception);

        Assert.Equal(estimated, System.Text.Encoding.UTF8.GetByteCount(LogExportText.Line(line, null)));
    }

    [Theory(DisplayName = "S-4: the file is named for the Japan time it was made, as .log or as .log.gz")]
    [InlineData(false, "carina-logs-20310305-081500.log", "text/plain; charset=utf-8")]
    [InlineData(true, "carina-logs-20310305-081500.log.gz", "application/gzip")]
    public void TheFileIsNamedForTheJapanTime(bool compressed, string name, string mediaType)
    {
        Assert.Equal((name, mediaType), (LogExportText.FileName(Asked, compressed), LogExportText.MediaTypeOf(compressed)));
    }

    private static async IAsyncEnumerable<LogLine> FailingAfterOne()
    {
        await Task.Yield();

        yield return Line(LogLevel.Information, LogSource.Api, "Carina.Made.Up", "Read.");

        throw new InvalidOperationException("The made-up store fell over.");
    }

    private static string Unpacked(byte[] packed)
    {
        using MemoryStream source = new(packed);
        using GZipStream unpacked = new(source, CompressionMode.Decompress);
        using StreamReader reader = new(unpacked, System.Text.Encoding.UTF8);

        return reader.ReadToEnd();
    }

    private static LogExportHeading Heading(LogLine line, bool compressed)
        => new(
            Asked,
            new LogLineExport(new LogExportSize(1, 1, compressed, false), new LogLineFilter(), null, [], null, new[] { line }.ToAsyncEnumerable()),
            "1.2.3",
            "4.5.6");

    private static LogLineExport Export(LogLineFilter filter, LogRecordingTimes? recording, IReadOnlyList<LogWindow> windows)
        => new(new LogExportSize(0, 0, false, false), filter, recording, windows, null, AsyncEnumerable.Empty<LogLine>());

    private static LogLine Line(LogLevel level, LogSource source, string category, string message, string? exception = null)
        => LogLine.Rehydrate(1, Morning, source, level, category, message, exception, null);
}

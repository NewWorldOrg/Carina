using System.Net;

using Carina.Domain.Logs;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class ExportLogLinesActionTests
{
    [Fact(DisplayName = "FR-008: the lines chosen come as a UTF-8 text file named for the Japan time, newest first")]
    public async Task TheLinesChosenComeAsATextFile()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            Line(1, LogLevel.Warning, LogSource.Driver, "The made-up card did not answer.", "System.TimeoutException: made up"),
            Line(2, LogLevel.Information, LogSource.Api, "A made-up line."),
            Line(3, LogLevel.Critical, LogSource.Api, "The made-up store fell over."));

        using HttpResponseMessage response = await feature.Client.GetAsync(new Uri("/api/logs/export?level=warning&level=error", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("logs-20310304-210000.txt", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal(
            "2031-03-04 21:00:03.000 CRITICAL API Carina.Made.Up The made-up store fell over.\n"
            + "2031-03-04 21:00:01.000 WARN driver Carina.Made.Up The made-up card did not answer.\n"
            + "    System.TimeoutException: made up\n",
            System.Text.Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()));
    }

    [Fact(DisplayName = "FR-008: more than 10,000 lines are cut to the newest 10,000, and the last line says how many were left out")]
    public async Task MoreThanTenThousandLinesAreCut()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold([.. Enumerable.Range(1, LogLineExport.MostExported + 2).Select(id => Line(id, LogLevel.Information, LogSource.Api, $"line {id}"))]);

        using HttpResponseMessage response = await feature.Client.GetAsync(new Uri("/api/logs/export", UriKind.Relative));

        string[] written = (await response.Content.ReadAsStringAsync()).TrimEnd('\n').Split('\n');
        Assert.Equal(LogLineExport.MostExported + 1, written.Length);
        Assert.EndsWith($"line {LogLineExport.MostExported + 2}", written[0], StringComparison.Ordinal);
        Assert.EndsWith("line 3", written[^2], StringComparison.Ordinal);
        Assert.Equal("2 older lines were left out.", written[^1]);
    }

    [Theory(DisplayName = "FR-008: an export asked for outside what it answers is refused in the envelope")]
    [InlineData("source=99")]
    [InlineData("level=critical")]
    [InlineData("recording=nonsense")]
    public async Task AnExportOutsideWhatItAnswersIsRefused(string query)
    {
        await using LogsFeature feature = new();

        (HttpStatusCode status, System.Text.Json.JsonElement body) = await feature.GetAsync("/api/logs/export?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
    }

    private static LogLine Line(long id, LogLevel level, LogSource source, string message, string? exception = null)
        => LogLine.Rehydrate(id, LogsFeature.Noon.AddSeconds(id), source, level, "Carina.Made.Up", message, exception, null);
}

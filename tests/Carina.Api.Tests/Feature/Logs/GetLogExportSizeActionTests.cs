using System.Net;
using System.Text.Json;

using Carina.Domain.Logs;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class GetLogExportSizeActionTests
{
    [Fact(DisplayName = "FR-010: the size of an export is the count and the bytes of the lines the same choice would write")]
    public async Task TheSizeIsTheCountAndTheBytesOfTheLinesChosen()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            Line(1, LogLevel.Warning, "Écrit."),
            Line(2, LogLevel.Information, "Not chosen."),
            Line(3, LogLevel.Warning, "line"));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs/export/size?level=warning&from=2031-03-04T12:00:00Z");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            """{"lines":2,"bytes":123,"compressed":false,"tooLarge":false}""",
            body.GetProperty("data").GetRawText());
    }

    [Theory(DisplayName = "FR-010: the size says whether the export would be compressed and whether it would be refused")]
    [InlineData(60, 1_000, false, false)]
    [InlineData(59, 1_000, true, false)]
    [InlineData(10, 59, true, true)]
    public async Task TheSizeSaysWhetherTheExportWouldBeCompressedOrRefused(long compressedAbove, long refusedAbove, bool compressed, bool tooLarge)
    {
        await using LogsFeature feature = new();
        feature.Limits = new LogExportLimits(compressedAbove, refusedAbove);
        feature.Lines.Hold(Line(1, LogLevel.Warning, "line"));

        (_, JsonElement body) = await feature.GetAsync("/api/logs/export/size");

        JsonElement data = body.GetProperty("data");
        Assert.Equal((compressed, tooLarge), (data.GetProperty("compressed").GetBoolean(), data.GetProperty("tooLarge").GetBoolean()));
    }

    [Theory(DisplayName = "FR-010: a size asked for outside what it answers is refused in the envelope")]
    [InlineData("source=99")]
    [InlineData("level=critical")]
    [InlineData("recording=nonsense")]
    [InlineData("from=2031-03-04T12:00:01Z&to=2031-03-04T12:00:00Z")]
    public async Task ASizeOutsideWhatItAnswersIsRefused(string query)
    {
        await using LogsFeature feature = new();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs/export/size?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
    }

    private static LogLine Line(long id, LogLevel level, string message)
        => LogLine.Rehydrate(id, LogsFeature.Noon.AddSeconds(id), LogSource.Api, level, "Carina.Made.Up", message, null, null);
}

using System.Net;
using System.Text.Json;

using Carina.Domain.Logs;
using Carina.Domain.Recordings;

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

    [Fact(DisplayName = "FR-004, FR-010: the size of a recording's export counts the lines of its times and the lines outside them that name it")]
    public async Task TheSizeOfARecordingsExportCountsTheLinesThatNameIt()
    {
        await using LogsFeature feature = new();
        RecordingId recording = RecordingId.New();
        feature.Recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", LogsFeature.Noon.AddMinutes(-30), LogsFeature.Noon.AddMinutes(-20));
        feature.Lines.Hold(
            Line(1, LogLevel.Information, "Within.", LogsFeature.Noon.AddMinutes(-25)),
            Line(2, LogLevel.Information, "Outside.", LogsFeature.Noon.AddMinutes(-5)),
            Line(3, LogLevel.Information, "Removed.", LogsFeature.Noon.AddMinutes(-4), [new LogSubject(LogSubjectKind.Recording, recording.Wire)]));

        (_, JsonElement body) = await feature.GetAsync($"/api/logs/export/size?recording={recording.Wire}");

        Assert.Equal(2, body.GetProperty("data").GetProperty("lines").GetInt64());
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

    private static LogLine Line(long id, LogLevel level, string message, DateTime? at = null, IReadOnlyList<LogSubject>? subjects = null)
        => LogLine.Rehydrate(id, at ?? LogsFeature.Noon.AddSeconds(id), LogSource.Api, level, "Carina.Made.Up", message, null, subjects);
}

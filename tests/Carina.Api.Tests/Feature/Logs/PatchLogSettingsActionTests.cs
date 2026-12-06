using System.Net;
using System.Text.Json;

using Carina.Domain.Logs;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class PatchLogSettingsActionTests
{
    private const string Path = "/api/logs/settings";

    [Fact(DisplayName = "FR-007: shortening the days kept answers the new days and forgets the lines past them at once")]
    public async Task ShorteningTheDaysKeptForgetsTheLinesPastThemAtOnce()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(Line(1, LogsFeature.Noon.AddDays(-8)), Line(2, LogsFeature.Noon.AddDays(-6)));

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(Path, """{"retentionDays":7}""");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"retentionDays":7}""", body.GetProperty("data").GetRawText());
        Assert.Equal([2L], feature.Lines.Held.Select(line => line.Id));
    }

    [Fact(DisplayName = "FR-007: the lines can be kept without an end again")]
    public async Task TheLinesCanBeKeptWithoutAnEndAgain()
    {
        await using LogsFeature feature = new();
        feature.Settings.Hold(30);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(Path, """{"retentionDays":null}""");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").GetProperty("retentionDays").ValueKind);
    }

    [Theory(DisplayName = "FR-007: days that are not offered, or a body that does not name them, are refused in the envelope and change nothing")]
    [InlineData("""{"retentionDays":14}""")]
    [InlineData("""{"retentionDays":0}""")]
    [InlineData("""{}""")]
    [InlineData("""{"retentionDays":7,"other":1}""")]
    public async Task DaysNotOfferedAreRefused(string json)
    {
        await using LogsFeature feature = new();
        feature.Settings.Hold(30);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(Path, json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Equal(30, LogSettings.RetentionDaysOver(await feature.Settings.ReadAsync(CancellationToken.None)));
    }

    private static LogLine Line(long id, DateTime at)
        => LogLine.Rehydrate(id, at, LogSource.Api, LogLevel.Information, "Carina.Made.Up", "A made-up line.", null, null);
}

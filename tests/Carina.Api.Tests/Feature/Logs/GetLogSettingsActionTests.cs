using System.Net;
using System.Text.Json;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class GetLogSettingsActionTests
{
    [Fact(DisplayName = "FR-007: with nothing chosen the lines are kept without an end")]
    public async Task WithNothingChosenTheLinesAreKeptWithoutAnEnd()
    {
        await using LogsFeature feature = new();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs/settings");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"retentionDays":null}""", body.GetProperty("data").GetRawText());
    }

    [Fact(DisplayName = "FR-007: the days chosen are read back")]
    public async Task TheDaysChosenAreReadBack()
    {
        await using LogsFeature feature = new();
        feature.Settings.Hold(90);

        (_, JsonElement body) = await feature.GetAsync("/api/logs/settings");

        Assert.Equal(90, body.GetProperty("data").GetProperty("retentionDays").GetInt32());
    }
}

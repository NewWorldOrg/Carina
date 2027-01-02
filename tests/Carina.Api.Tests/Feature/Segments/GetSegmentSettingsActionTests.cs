using System.Net;
using System.Text.Json;

using Carina.Domain.Segments;

namespace Carina.Api.Tests.Feature.Segments;

[Trait("Category", "Feature")]
public sealed class GetSegmentSettingsActionTests
{
    [Fact(DisplayName = "BR-CD-039: with no row held the threshold reads at 0.70, nobody has changed it, and the speech model is the standard one")]
    public async Task WithNoRowHeldTheThresholdReadsAtItsDefault()
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync();
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["skipThreshold", "skipThresholdChangedAt", "speechModel"], data.EnumerateObject().Select(field => field.Name).ToArray());
        Assert.Equal(0.70, data.GetProperty("skipThreshold").GetDouble());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("skipThresholdChangedAt").ValueKind);
        Assert.Equal("first", data.GetProperty("speechModel").GetString());
        Assert.Equal(0, feature.Settings.Saves);
    }

    [Theory(DisplayName = "BR-CD-039: the speech model reads as the one chosen, and as the standard one while the row names one that is not listed")]
    [InlineData("second", "second")]
    [InlineData("fourth", "first")]
    [InlineData("a model of a later version", "first")]
    public async Task TheSpeechModelReadsAsTheOneChosen(string held, string read)
    {
        await using var feature = new SegmentSettingsFeature();
        await feature.Settings.SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.8, SegmentSettingsFeature.Noon, new SpeechModelId(held)), CancellationToken.None);

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(read, body.GetProperty("data").GetProperty("speechModel").GetString());
    }

    [Fact(DisplayName = "a caller who has not signed in cannot read the settings")]
    public async Task ACallerWhoHasNotSignedInCannotRead()
    {
        await using var feature = new SegmentSettingsFeature();
        using HttpClient anonymous = feature.Anonymous();

        using HttpResponseMessage read = await anonymous.GetAsync(new Uri(SegmentSettingsFeature.Path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, read.StatusCode);
        Assert.Equal(0, feature.Settings.Reads);
        Assert.Equal(0, feature.Settings.Saves);
    }
}

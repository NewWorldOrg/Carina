using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Segments;

[Trait("Category", "Feature")]
public sealed class DownloadSpeechModelActionTests
{
    private const string Third = "/api/segments/speech-models/third/download";

    private static readonly SpeechModel Wanted = SegmentSettingsFeature.Third;

    [Fact(DisplayName = "BR-CD-039: asking for a speech model is accepted, answers it as downloading, wakes whoever downloads and leaves one line")]
    public async Task AskingForASpeechModelIsAccepted()
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Third);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal(
            $$"""{"id":"third","bytes":{{Wanted.Bytes}},"state":"downloading","received":0,"failure":null,"short":null}""",
            body.GetProperty("data").GetRawText());
        Assert.True(feature.Told.TryTake());
        Assert.Equal(Wanted, feature.Board.Next()?.Model);
        SaidLine line = Assert.Single(feature.Heard.By<SpeechModelService>());
        Assert.Equal((LogLevel.Information, "third"), (line.Level, Assert.Single(line.Values, value => value.Key == "Model").Value));
    }

    [Fact(DisplayName = "BR-CD-039: a speech model asked for while another is being downloaded waits for its turn")]
    public async Task ASpeechModelAskedForWhileAnotherIsDownloadedWaits()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lose(SegmentSettingsFeature.Second);
        await feature.SendAsync(HttpMethod.Post, "/api/segments/speech-models/second/download");

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Third);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("waiting", body.GetProperty("data").GetProperty("state").GetString());
    }

    [Fact(DisplayName = "BR-CD-039: asking twice for a speech model downloads it once, and the second leaves no line")]
    public async Task AskingTwiceDownloadsItOnce()
    {
        await using var feature = new SegmentSettingsFeature();
        await feature.SendAsync(HttpMethod.Post, Third);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Third);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("downloading", body.GetProperty("data").GetProperty("state").GetString());
        Assert.Single(feature.Heard.By<SpeechModelService>());
        Assert.Equal(Wanted, feature.Board.Next()?.Model);
        Assert.Null(feature.Board.Next());
    }

    [Fact(DisplayName = "BR-CD-039: asking for a speech model that is ready answers it as it stands, downloads nothing and leaves no line")]
    public async Task AskingForASpeechModelThatIsReadyDownloadsNothing()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Hold(Wanted);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Third);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("ready", body.GetProperty("data").GetProperty("state").GetString());
        Assert.Null(feature.Board.Next());
        Assert.Empty(feature.Heard.By<SpeechModelService>());
    }

    [Fact(DisplayName = "BR-CD-039: a speech model that failed is tried again when it is asked for")]
    public async Task ASpeechModelThatFailedIsTriedAgain()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Board.Ask(Wanted);
        SpeechModelDownload download = feature.Board.Next()!;
        feature.Board.End(download, new SpeechModelPutOff(new SpeechModelSetback(SpeechModelFailure.Unreachable), SegmentSettingsFeature.Noon.AddHours(1)));
        Assert.Equal(SpeechModelState.Failed, feature.Board.Of(Wanted).State);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Third);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("downloading", body.GetProperty("data").GetProperty("state").GetString());
        Assert.Equal(Wanted, feature.Board.Next()?.Model);
    }

    [Theory(DisplayName = "BR-CD-039: asking for a speech model that is not listed, one this machine cannot run included, finds nothing and wakes nobody")]
    [InlineData("fourth")]
    [InlineData("Third")]
    [InlineData("a%20model%20of%20a%20later%20version")]
    public async Task ASpeechModelThatIsNotListedIsNotFound(string id)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, $"/api/segments/speech-models/{id}/download");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("""{"refusal":"noSuchModel"}""", body.GetProperty("data").GetRawText());
        Assert.False(feature.Told.TryTake());
    }

    [Fact(DisplayName = "a caller who has not signed in cannot ask for a speech model")]
    public async Task ACallerWhoHasNotSignedInCannotAsk()
    {
        await using var feature = new SegmentSettingsFeature();
        using HttpClient anonymous = feature.Anonymous();

        using StringContent nothing = new(string.Empty, System.Text.Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await anonymous.PostAsync(new Uri(Third, UriKind.Relative), nothing);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(feature.Board.Next());
    }
}

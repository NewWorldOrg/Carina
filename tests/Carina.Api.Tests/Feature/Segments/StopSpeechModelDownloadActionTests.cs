using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Segments;

[Trait("Category", "Feature")]
public sealed class StopSpeechModelDownloadActionTests
{
    private const string Third = "/api/segments/speech-models/third/download";

    private static readonly SpeechModel Wanted = SegmentSettingsFeature.Third;

    [Fact(DisplayName = "BR-CD-039: a download called off is answered as missing at once, is told to stop, and leaves one line")]
    public async Task ADownloadCalledOffIsMissingAtOnce()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Board.Ask(Wanted);
        SpeechModelDownload download = feature.Board.Next()!;
        feature.Board.Receive(download, 100);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Delete, Third);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            $$"""{"id":"third","bytes":{{Wanted.Bytes}},"state":"missing","received":null,"failure":null,"short":null}""",
            body.GetProperty("data").GetRawText());
        Assert.True(download.IsCalledOff);
        SaidLine line = Assert.Single(feature.Heard.By<SpeechModelService>());
        Assert.Equal((LogLevel.Information, "third"), (line.Level, Assert.Single(line.Values, value => value.Key == "Model").Value));
    }

    [Fact(DisplayName = "BR-CD-039: a speech model that waits is taken out of line, and the one being downloaded goes on")]
    public async Task ASpeechModelThatWaitsIsTakenOutOfLine()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lose(SegmentSettingsFeature.Second);
        feature.Board.Ask(SegmentSettingsFeature.Second);
        feature.Board.Ask(Wanted);
        SpeechModelDownload download = feature.Board.Next()!;

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Delete, Third);
        feature.Board.End(download);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("missing", body.GetProperty("data").GetProperty("state").GetString());
        Assert.False(download.IsCalledOff);
        Assert.Null(feature.Board.Next());
    }

    [Theory(DisplayName = "BR-CD-039: calling off a speech model that neither waits nor is being downloaded answers it as it stands, and leaves no line")]
    [InlineData("first", "inUse")]
    [InlineData("second", "ready")]
    [InlineData("third", "missing")]
    public async Task WithNothingToCallOffItIsAnsweredAsItStands(string id, string state)
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Board.Choose(SegmentSettingsFeature.First);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Delete, $"/api/segments/speech-models/{id}/download");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(state, body.GetProperty("data").GetProperty("state").GetString());
        Assert.Equal(["first-model.bin", "second-model.bin"], feature.Files.Names);
        Assert.Empty(feature.Heard.By<SpeechModelService>());
    }

    [Fact(DisplayName = "BR-CD-039: calling off a speech model that is not listed finds nothing")]
    public async Task ASpeechModelThatIsNotListedIsNotFound()
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Delete, "/api/segments/speech-models/fourth/download");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("""{"refusal":"noSuchModel"}""", body.GetProperty("data").GetRawText());
    }

    [Fact(DisplayName = "a caller who has not signed in cannot call a download off")]
    public async Task ACallerWhoHasNotSignedInCannotCallOff()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Board.Ask(Wanted);
        using HttpClient anonymous = feature.Anonymous();

        using HttpResponseMessage response = await anonymous.DeleteAsync(new Uri(Third, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(Wanted, feature.Board.Next()?.Model);
    }
}

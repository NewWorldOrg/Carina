using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Segments;

[Trait("Category", "Feature")]
public sealed class DeleteSpeechModelActionTests
{
    private const string Second = "/api/segments/speech-models/second";

    [Fact(DisplayName = "BR-CD-039: a speech model that is not needed is deleted and answered as missing, every other file stays, and deleting it again does nothing more and leaves no second line")]
    public async Task ASpeechModelThatIsNotNeededIsDeleted()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Hold(SegmentSettingsFeature.Third);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Delete, Second);
        (HttpStatusCode again, JsonElement same) = await feature.SendAsync(HttpMethod.Delete, Second);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (status, again));
        Assert.Equal(
            $$"""{"id":"second","bytes":{{SegmentSettingsFeature.Second.Bytes}},"state":"missing","received":null,"failure":null,"short":null}""",
            body.GetProperty("data").GetRawText());
        Assert.Equal(body.GetRawText(), same.GetRawText());
        Assert.Equal(["first-model.bin", "third-model.bin"], feature.Files.Names);
        Assert.Equal(2, feature.Settings.Turns);
        SaidLine line = Assert.Single(feature.Heard.By<SpeechModelService>());
        Assert.Equal((LogLevel.Information, "second"), (line.Level, Assert.Single(line.Values, value => value.Key == "Model").Value));
    }

    [Theory(DisplayName = "BR-CD-039: the speech model chosen is kept, whether its file is there or not")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSpeechModelChosenIsKept(bool isThere)
    {
        await using var feature = new SegmentSettingsFeature();
        await feature.PatchAsync(new { speechModel = "second" });

        if (!isThere)
        {
            feature.Files.Lose(SegmentSettingsFeature.Second);
        }

        await RefusedAsync(feature, Second, HttpStatusCode.Conflict, "chosen");
        Assert.Equal(isThere ? ["first-model.bin", "second-model.bin"] : ["first-model.bin"], feature.Files.Names);
    }

    [Fact(DisplayName = "BR-CD-039: the speech model that stands in for the one chosen is kept")]
    public async Task TheSpeechModelThatStandsInIsKept()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lose(SegmentSettingsFeature.First);

        await RefusedAsync(feature, Second, HttpStatusCode.Conflict, "inUse");
        Assert.Equal(["second-model.bin"], feature.Files.Names);
    }

    [Fact(DisplayName = "BR-CD-039: a speech model being downloaded and one that waits are to be called off first")]
    public async Task ASpeechModelInLineIsToBeCalledOffFirst()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lose(SegmentSettingsFeature.Second);
        feature.Board.Ask(SegmentSettingsFeature.Third);
        feature.Board.Ask(SegmentSettingsFeature.Second);

        await RefusedAsync(feature, "/api/segments/speech-models/third", HttpStatusCode.Conflict, "downloading");
        await RefusedAsync(feature, Second, HttpStatusCode.Conflict, "waiting");

        await feature.SendAsync(HttpMethod.Delete, $"{Second}/download");
        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Delete, Second);
        Assert.Equal(HttpStatusCode.OK, status);
    }

    [Fact(DisplayName = "BR-CD-039: a speech model whose file cannot be deleted is a conflict that says so, and stays ready")]
    public async Task ASpeechModelThatCannotBeDeletedStaysReady()
    {
        if (Environment.IsPrivilegedProcess)
        {
            return;
        }

        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lock();

        await RefusedAsync(feature, Second, HttpStatusCode.Conflict, "notDeleted");
        Assert.Equal(SpeechModelState.Ready, feature.Board.Of(SegmentSettingsFeature.Second).State);
    }

    [Fact(DisplayName = "BR-CD-039: deleting a speech model that is not listed finds nothing")]
    public async Task ASpeechModelThatIsNotListedIsNotFound()
    {
        await using var feature = new SegmentSettingsFeature();

        await RefusedAsync(feature, "/api/segments/speech-models/fourth", HttpStatusCode.NotFound, "noSuchModel");
        Assert.Equal(0, feature.Settings.Turns);
    }

    [Fact(DisplayName = "a caller who has not signed in cannot delete a speech model")]
    public async Task ACallerWhoHasNotSignedInCannotDelete()
    {
        await using var feature = new SegmentSettingsFeature();
        using HttpClient anonymous = feature.Anonymous();

        using HttpResponseMessage response = await anonymous.DeleteAsync(new Uri(Second, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(["first-model.bin", "second-model.bin"], feature.Files.Names);
    }

    private static async Task RefusedAsync(SegmentSettingsFeature feature, string path, HttpStatusCode expected, string refusal)
    {
        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Delete, path);

        Assert.Equal(expected, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.NotEmpty(body.GetProperty("message").GetString()!);
        Assert.Equal($$"""{"refusal":"{{refusal}}"}""", body.GetProperty("data").GetRawText());
        Assert.Empty(feature.Heard.By<SpeechModelService>());
    }
}

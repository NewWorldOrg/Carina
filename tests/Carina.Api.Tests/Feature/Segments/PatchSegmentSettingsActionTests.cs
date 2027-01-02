using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Carina.Api.Tests.Feature.Segments;

[Trait("Category", "Feature")]
public sealed class PatchSegmentSettingsActionTests
{
    [Fact(DisplayName = "changing the threshold leaves one line with what it was set to, and asking for what it already is leaves none")]
    public async Task ChangingTheThresholdLeavesALine()
    {
        await using var feature = new SegmentSettingsFeature();

        await feature.PatchAsync(new { skipThreshold = 0.65 });
        await feature.PatchAsync(new { skipThreshold = 0.65 });

        SaidLine line = Assert.Single(feature.Heard.By<SegmentSettingsService>());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(0.65, Assert.Single(line.Values, value => value.Key == "Threshold").Value);
    }

    [Fact(DisplayName = "BR-CV-002: changing the threshold on no row answers when it changed, and is read back")]
    public async Task ChangingTheThresholdOnNoRowIsReadBack()
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { skipThreshold = 0.65 });
        (_, JsonElement read) = await feature.GetAsync();
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0.65, data.GetProperty("skipThreshold").GetDouble());
        Assert.Equal(SegmentSettingsFeature.Noon, data.GetProperty("skipThresholdChangedAt").GetDateTime());
        Assert.Equal(0.65, read.GetProperty("data").GetProperty("skipThreshold").GetDouble());
        Assert.Equal(1, feature.Settings.Saves);
        Assert.Equal(1, feature.Settings.Turns);
    }

    [Theory(DisplayName = "BR-CV-002: a threshold is taken to the hundredth")]
    [InlineData(0.654, 0.65)]
    [InlineData(0.655, 0.66)]
    [InlineData(0.5, 0.5)]
    [InlineData(0.99, 0.99)]
    public async Task AThresholdIsTakenToTheHundredth(double sent, double taken)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { skipThreshold = sent });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(taken, body.GetProperty("data").GetProperty("skipThreshold").GetDouble());
    }

    [Theory(DisplayName = "BR-CV-002: a threshold outside 0.50 to 0.99 is refused naming it, and nothing is written")]
    [InlineData("""{"skipThreshold":0.49}""")]
    [InlineData("""{"skipThreshold":0.4999}""")]
    [InlineData("""{"skipThreshold":1.00}""")]
    [InlineData("""{"skipThreshold":0.9901}""")]
    [InlineData("""{"skipThreshold":1}""")]
    [InlineData("""{"skipThreshold":-0.7}""")]
    public async Task AThresholdOutsideTheRangeIsRefused(string json)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("skipThreshold", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").ValueKind);
        Assert.Equal(0, feature.Settings.Saves);
        Assert.Equal(0, feature.Settings.Turns);
    }

    [Fact(DisplayName = "BR-CV-002: sending the threshold that stands writes nothing and keeps when it last changed")]
    public async Task SendingTheThresholdThatStandsWritesNothing()
    {
        await using var feature = new SegmentSettingsFeature();
        (HttpStatusCode untouched, JsonElement unset) = await feature.PatchAsync(new { skipThreshold = 0.70 });
        feature.Clock.Now = SegmentSettingsFeature.Noon.AddMinutes(5);
        await feature.PatchAsync(new { skipThreshold = 0.8 });
        feature.Clock.Now = SegmentSettingsFeature.Noon.AddMinutes(10);

        (HttpStatusCode again, JsonElement body) = await feature.PatchAsync(new { skipThreshold = 0.8 });
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, untouched);
        Assert.Equal(JsonValueKind.Null, unset.GetProperty("data").GetProperty("skipThresholdChangedAt").ValueKind);
        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Equal(0.8, data.GetProperty("skipThreshold").GetDouble());
        Assert.Equal(SegmentSettingsFeature.Noon.AddMinutes(5), data.GetProperty("skipThresholdChangedAt").GetDateTime());
        Assert.Equal(1, feature.Settings.Saves);
        Assert.Equal(3, feature.Settings.Turns);
    }

    [Theory(DisplayName = "BR-CD-039: a change that names neither the threshold nor the speech model is refused naming both")]
    [InlineData("{}")]
    [InlineData("""{"skipThreshold":null}""")]
    [InlineData("""{"speechModel":null}""")]
    [InlineData("""{"skipThreshold":null,"speechModel":null}""")]
    [InlineData("null")]
    public async Task AChangeThatNamesNeitherIsRefused(string json)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("skipThreshold", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Contains("speechModel", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal(0, feature.Settings.Saves);
        Assert.Equal(0, feature.Settings.Turns);
    }

    [Fact(DisplayName = "BR-CD-039: choosing a speech model alone is read back, keeps the threshold and when it changed, and leaves one line")]
    public async Task ChoosingASpeechModelAloneIsReadBack()
    {
        await using var feature = new SegmentSettingsFeature();
        await feature.PatchAsync(new { skipThreshold = 0.65 });
        feature.Clock.Now = SegmentSettingsFeature.Noon.AddMinutes(5);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { speechModel = "second" });
        (_, JsonElement read) = await feature.GetAsync();
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("second", data.GetProperty("speechModel").GetString());
        Assert.Equal(0.65, data.GetProperty("skipThreshold").GetDouble());
        Assert.Equal(SegmentSettingsFeature.Noon, data.GetProperty("skipThresholdChangedAt").GetDateTime());
        Assert.Equal("second", read.GetProperty("data").GetProperty("speechModel").GetString());
        Assert.Equal(2, feature.Settings.Saves);
        Assert.Equal("second", Assert.Single(Assert.Single(feature.Heard.By<SegmentSettingsService>(), line => line.Values.Any(value => value.Key == "Model")).Values, value => value.Key == "Model").Value);
    }

    [Fact(DisplayName = "BR-CD-039: choosing a speech model on no row keeps the threshold at its default, changed by nobody")]
    public async Task ChoosingASpeechModelOnNoRowKeepsTheThresholdAtItsDefault()
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { speechModel = "second" });
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0.70, data.GetProperty("skipThreshold").GetDouble());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("skipThresholdChangedAt").ValueKind);
        Assert.Equal("second", data.GetProperty("speechModel").GetString());
    }

    [Fact(DisplayName = "BR-CD-039: the threshold and the speech model sent together are written as one row, once")]
    public async Task BothSentTogetherAreWrittenOnce()
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { skipThreshold = 0.8, speechModel = "second" });
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0.8, data.GetProperty("skipThreshold").GetDouble());
        Assert.Equal(SegmentSettingsFeature.Noon, data.GetProperty("skipThresholdChangedAt").GetDateTime());
        Assert.Equal("second", data.GetProperty("speechModel").GetString());
        Assert.Equal(1, feature.Settings.Saves);
    }

    [Theory(DisplayName = "one of the two sent as null is left as it stands")]
    [InlineData("""{"skipThreshold":0.8,"speechModel":null}""", 0.8, "first")]
    [InlineData("""{"skipThreshold":null,"speechModel":"second"}""", 0.70, "second")]
    public async Task OneOfTheTwoSentAsNullIsLeftAsItStands(string json, double threshold, string model)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((threshold, model), (data.GetProperty("skipThreshold").GetDouble(), data.GetProperty("speechModel").GetString()));
    }

    [Theory(DisplayName = "BR-CD-039: a speech model that is not listed is refused naming it, even beside a threshold that would be taken, and nothing is written")]
    [InlineData("""{"speechModel":"a model of a later version"}""", "speechModel")]
    [InlineData("""{"speechModel":""}""", "speechModel")]
    [InlineData("""{"speechModel":"Second"}""", "speechModel")]
    [InlineData("""{"speechModel":"fourth"}""", "speechModel")]
    [InlineData("""{"speechModel":2}""", "speechModel")]
    [InlineData("""{"skipThreshold":0.8,"speechModel":"a model of a later version"}""", "speechModel")]
    [InlineData("""{"skipThreshold":0.2,"speechModel":"second"}""", "skipThreshold")]
    public async Task ASpeechModelThatIsNotListedIsRefused(string json, string named)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(named, body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal(0, feature.Settings.Saves);
        Assert.Equal(0, feature.Settings.Turns);
    }

    [Fact(DisplayName = "BR-CD-039: choosing the speech model already chosen writes nothing and wakes no download, even while its file is not there")]
    public async Task ChoosingTheSpeechModelAlreadyChosenWritesNothing()
    {
        await using var feature = new SegmentSettingsFeature();
        await feature.PatchAsync(new { speechModel = "second" });
        Assert.True(feature.Told.TryTake());
        feature.Files.Lose(SegmentSettingsFeature.Second);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { speechModel = "second" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("second", body.GetProperty("data").GetProperty("speechModel").GetString());
        Assert.Equal(1, feature.Settings.Saves);
        Assert.False(feature.Told.TryTake());

        await feature.PatchAsync(new { skipThreshold = 0.8, speechModel = "second" });

        Assert.Equal((0.8, new SpeechModelId("second")), await KeptAsync(feature));
    }

    [Fact(DisplayName = "BR-CD-039: sending the standard speech model while nobody has chosen stores no choice and answers with it, even while its file is not there")]
    public async Task SendingTheStandardSpeechModelWhileNobodyHasChosenStoresNoChoice()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lose(SegmentSettingsFeature.First);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(new { speechModel = "first" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("first", body.GetProperty("data").GetProperty("speechModel").GetString());
        Assert.Equal(0, feature.Settings.Saves);

        await feature.PatchAsync(new { skipThreshold = 0.8, speechModel = "first" });

        Assert.Equal((0.8, null), await KeptAsync(feature));
    }

    [Theory(DisplayName = "BR-CD-039: choosing another speech model wakes whoever downloads, and sending the one chosen, the threshold alone or something refused does not")]
    [InlineData("""{"speechModel":"second"}""", true)]
    [InlineData("""{"skipThreshold":0.8,"speechModel":"second"}""", true)]
    [InlineData("""{"speechModel":"first"}""", false)]
    [InlineData("""{"skipThreshold":0.8}""", false)]
    [InlineData("""{"skipThreshold":0.8,"speechModel":null}""", false)]
    [InlineData("""{"speechModel":"third"}""", false)]
    [InlineData("""{"speechModel":"fourth"}""", false)]
    [InlineData("""{"skipThreshold":0.2,"speechModel":"second"}""", false)]
    public async Task ChoosingAnotherSpeechModelWakesWhoeverDownloads(string json, bool wakes)
    {
        await using var feature = new SegmentSettingsFeature();

        await feature.PatchAsync(json);

        Assert.Equal(wakes, feature.Told.TryTake());
    }

    [Fact(DisplayName = "BR-CD-039: the speech model chosen hears from the moment the choice is answered")]
    public async Task TheSpeechModelChosenHearsAtOnce()
    {
        await using var feature = new SegmentSettingsFeature();

        await feature.PatchAsync(new { speechModel = "second" });

        Assert.Equal(new SpeechModelInUse(SegmentSettingsFeature.Second, true), feature.Board.InUse);
    }

    [Theory(DisplayName = "BR-CD-039: a speech model that was not downloaded, or whose file is still being checked, cannot be chosen: it is a conflict that says so, and nothing is written, the threshold beside it included")]
    [InlineData("""{"speechModel":"third"}""", false)]
    [InlineData("""{"speechModel":"third"}""", true)]
    [InlineData("""{"skipThreshold":0.8,"speechModel":"third"}""", false)]
    public async Task ASpeechModelThatIsNotReadyCannotBeChosen(string json, bool isBeingChecked)
    {
        await using var feature = new SegmentSettingsFeature();

        if (isBeingChecked)
        {
            feature.Files.PutInByHand(SegmentSettingsFeature.Third, SegmentSettingsFeature.Noon);
        }

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("third", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal("""{"refusal":"notReady"}""", body.GetProperty("data").GetRawText());
        Assert.Equal(0, feature.Settings.Saves);
        Assert.Empty(feature.Heard.By<SegmentSettingsService>());
    }

    [Fact(DisplayName = "BR-CD-039: the speech model that stands in for the one chosen can be chosen itself, and the one before goes on being downloaded")]
    public async Task TheSpeechModelThatStandsInCanBeChosen()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Files.Lose(SegmentSettingsFeature.First);
        feature.Board.Ask(SegmentSettingsFeature.First);
        SpeechModelDownload? download = feature.Board.Next();

        (HttpStatusCode status, _) = await feature.PatchAsync(new { speechModel = "second" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((SegmentSettingsFeature.First, false), (download?.Model, download?.IsCalledOff));
        Assert.Equal(SpeechModelState.Downloading, feature.Board.Of(SegmentSettingsFeature.First).State);
    }

    [Theory(DisplayName = "a change naming the threshold as anything but a number is refused naming it")]
    [InlineData("""{"skipThreshold":true}""")]
    [InlineData("""{"skipThreshold":[0.7]}""")]
    public async Task AChangeNamingTheThresholdAsAnythingButANumberIsRefused(string json)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("skipThreshold", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal(0, feature.Settings.Saves);
    }

    [Theory(DisplayName = "BR-CD-013: a change naming a setting this cannot change, learning included, is refused naming it, even beside the threshold")]
    [InlineData("""{"learning":true}""", "learning")]
    [InlineData("""{"learning":false,"skipThreshold":0.8}""", "learning")]
    [InlineData("""{"skipThreshold":0.8,"other":1}""", "other")]
    [InlineData("""{"skipThreshold":0.8,"threshold":0.8}""", "threshold")]
    public async Task AChangeNamingASettingThisCannotChangeIsRefused(string json, string named)
    {
        await using var feature = new SegmentSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(named, body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal(0, feature.Settings.Saves);
    }

    [Fact(DisplayName = "a change sent from another origin is refused and writes nothing")]
    public async Task AChangeSentFromAnotherOriginIsRefused()
    {
        await using var feature = new SegmentSettingsFeature();
        feature.Client.DefaultRequestHeaders.Remove(HeaderNames.Origin);
        feature.Client.DefaultRequestHeaders.Add(HeaderNames.Origin, "https://elsewhere.example");

        (HttpStatusCode status, _) = await feature.PatchAsync(new { skipThreshold = 0.8 });

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(0, feature.Settings.Saves);
    }

    [Fact(DisplayName = "a change sent as a form is refused and writes nothing")]
    public async Task AChangeSentAsAFormIsRefused()
    {
        await using var feature = new SegmentSettingsFeature();
        using var form = new StringContent("skipThreshold=0.8", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");

        using HttpResponseMessage response = await feature.Client.PatchAsync(
            new Uri(SegmentSettingsFeature.Path, UriKind.Relative),
            form);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, feature.Settings.Saves);
    }

    [Fact(DisplayName = "a caller who has not signed in cannot change the settings")]
    public async Task ACallerWhoHasNotSignedInCannotChange()
    {
        await using var feature = new SegmentSettingsFeature();
        using HttpClient anonymous = feature.Anonymous();

        using HttpResponseMessage changed = await anonymous.PatchAsJsonAsync(
            new Uri(SegmentSettingsFeature.Path, UriKind.Relative),
            new { skipThreshold = 0.8 });

        Assert.Equal(HttpStatusCode.Unauthorized, changed.StatusCode);
        Assert.Equal(0, feature.Settings.Reads);
        Assert.Equal(0, feature.Settings.Saves);
    }

    private static async Task<(double Threshold, SpeechModelId? Model)> KeptAsync(SegmentSettingsFeature feature)
    {
        SegmentSettings? kept = await feature.Settings.ReadAsync(CancellationToken.None);

        return (kept!.SkipThreshold, kept.SpeechModel);
    }
}

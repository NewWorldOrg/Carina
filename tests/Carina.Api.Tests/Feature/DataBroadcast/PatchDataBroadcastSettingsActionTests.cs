using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.DataBroadcast;

namespace Carina.Api.Tests.Feature.DataBroadcast;

[Trait("Category", "Feature")]
public sealed class PatchDataBroadcastSettingsActionTests
{
    private static (bool, bool, bool, bool, bool) SwitchesIn(JsonElement data)
        => (data.GetProperty("opensAutomatically").GetBoolean(),
            data.GetProperty("allowsCommunication").GetBoolean(),
            data.GetProperty("handsTheReceiverId").GetBoolean(),
            data.GetProperty("allowsHybridcast").GetBoolean(),
            data.GetProperty("playsSounds").GetBoolean());

    [Theory(DisplayName = "BR-BD-016: each switch is turned on and off on its own, answered and read back, and the others stay at their defaults")]
    [InlineData("opensAutomatically", true, true, false, false, false, true)]
    [InlineData("allowsCommunication", true, false, true, false, false, true)]
    [InlineData("handsTheReceiverId", true, false, false, true, false, true)]
    [InlineData("allowsHybridcast", true, false, false, false, true, true)]
    [InlineData("playsSounds", false, false, false, false, false, false)]
    public async Task EachSwitchIsTurnedOnItsOwn(string name, bool turnedTo, bool opens, bool communication, bool receiverId, bool hybridcast, bool sounds)
    {
        await using var feature = new DataBroadcastSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync($$"""{"{{name}}":{{(turnedTo ? "true" : "false")}}}""");
        (_, JsonElement read) = await feature.GetAsync();
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((opens, communication, receiverId, hybridcast, sounds), SwitchesIn(data));
        Assert.Equal(DataBroadcastSettingsFeature.Noon, data.GetProperty("changedAt").GetDateTime());
        Assert.Equal(DataBroadcastSettingsFeature.Noon, data.GetProperty("switchesChangedAt").GetDateTime());
        Assert.Equal(data.GetRawText(), read.GetProperty("data").GetRawText());
        Assert.Equal((1, 1), (feature.Settings.Saves, feature.Settings.Turns));

        feature.Clock.Now = DataBroadcastSettingsFeature.Noon.AddMinutes(1);
        (HttpStatusCode back, JsonElement backBody) = await feature.PatchAsync($$"""{"{{name}}":{{(turnedTo ? "false" : "true")}}}""");

        Assert.Equal(HttpStatusCode.OK, back);
        Assert.Equal((false, false, false, false, true), SwitchesIn(backBody.GetProperty("data")));
        Assert.Equal(DataBroadcastSettingsFeature.Noon.AddMinutes(1), backBody.GetProperty("data").GetProperty("changedAt").GetDateTime());
    }

    [Fact(DisplayName = "BR-BD-016: several switches move in one change, and what is not named stays as it stands")]
    public async Task SeveralSwitchesMoveInOneChange()
    {
        await using var feature = new DataBroadcastSettingsFeature();
        feature.Settings.Hold(new DataBroadcastSwitches(true, true, true, true, true));

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync("""{"allowsCommunication":false,"handsTheReceiverId":false,"allowsHybridcast":false}""");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((true, false, false, false, true), SwitchesIn(body.GetProperty("data")));
    }

    [Fact(DisplayName = "BR-BD-016: switching leaves where the receiver is as it was registered")]
    public async Task SwitchingLeavesWhereTheReceiverIs()
    {
        await using var feature = new DataBroadcastSettingsFeature();
        await feature.PutAsync("""{"postalCode":"0000000","prefecture":13}""");

        (_, JsonElement body) = await feature.PatchAsync("""{"playsSounds":false}""");
        JsonElement data = body.GetProperty("data");

        Assert.Equal(("0000000", 13), (data.GetProperty("postalCode").GetString(), data.GetProperty("prefecture").GetInt32()));
    }

    [Fact(DisplayName = "BR-BD-016: registering where the receiver is says nothing was switched, and keeps when the switches were last written")]
    public async Task RegisteringKeepsWhenTheSwitchesWereWritten()
    {
        await using var feature = new DataBroadcastSettingsFeature();

        (_, JsonElement registered) = await feature.PutAsync("""{"postalCode":"0000000","prefecture":13}""");
        feature.Clock.Now = DataBroadcastSettingsFeature.Noon.AddMinutes(1);
        await feature.PatchAsync("""{"playsSounds":false}""");
        feature.Clock.Now = DataBroadcastSettingsFeature.Noon.AddMinutes(2);
        (_, JsonElement moved) = await feature.PutAsync("""{"postalCode":"0000001","prefecture":13}""");

        Assert.Equal(JsonValueKind.Null, registered.GetProperty("data").GetProperty("switchesChangedAt").ValueKind);
        Assert.Equal(DataBroadcastSettingsFeature.Noon.AddMinutes(1), moved.GetProperty("data").GetProperty("switchesChangedAt").GetDateTime());
        Assert.Equal(DataBroadcastSettingsFeature.Noon.AddMinutes(2), moved.GetProperty("data").GetProperty("changedAt").GetDateTime());
    }

    [Fact(DisplayName = "BR-BD-016: switching to what stands writes nothing and keeps when it last changed")]
    public async Task SwitchingToWhatStandsWritesNothing()
    {
        await using var feature = new DataBroadcastSettingsFeature();
        await feature.PatchAsync("""{"allowsCommunication":true}""");
        feature.Clock.Now = DataBroadcastSettingsFeature.Noon.AddMinutes(10);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync("""{"allowsCommunication":true,"playsSounds":true}""");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(DataBroadcastSettingsFeature.Noon, body.GetProperty("data").GetProperty("changedAt").GetDateTime());
        Assert.Equal((1, 2), (feature.Settings.Saves, feature.Settings.Turns));
    }

    [Theory(DisplayName = "BR-BD-016: a change that names no switch, names anything else or sends a switch as anything but true or false is refused, and nothing is written")]
    [InlineData("{}", "the body")]
    [InlineData("null", "the body")]
    [InlineData("""{"allowsCommunication":null}""", "the body")]
    [InlineData("""{"postalCode":"0000000"}""", "postalCode")]
    [InlineData("""{"allowsCommunication":"true"}""", "allowsCommunication")]
    [InlineData("""{"playsSounds":1}""", "playsSounds")]
    public async Task AChangeNamingNoSwitchOrAnythingElseIsRefused(string json, string named)
    {
        await using var feature = new DataBroadcastSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(json);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(named, body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal((0, 0), (feature.Settings.Saves, feature.Settings.Turns));
    }

    [Fact(DisplayName = "BR-BA-001: the switches are not changed without a session")]
    public async Task TheSwitchesAreNotChangedWithoutASession()
    {
        await using DataBroadcastSettingsFeature feature = new();
        using HttpClient anonymous = feature.Built.WithTestScheme().CreateClient();
        using StringContent content = new("""{"allowsCommunication":true}""", System.Text.Encoding.UTF8, "application/json");

        using HttpResponseMessage changed = await anonymous.PatchAsync(new Uri(DataBroadcastSettingsFeature.Path, UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.Unauthorized, changed.StatusCode);
        Assert.Equal(0, feature.Settings.Saves);
    }
}

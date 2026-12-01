using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.DataBroadcast;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Carina.Api.Tests.Feature.DataBroadcast;

[Trait("Category", "Feature")]
public sealed class GetDataBroadcastSettingsActionTests
{
    [Fact(DisplayName = "BR-BD-016: with no row held neither the postal code nor the prefecture is registered, every switch stands at its default, and nobody has changed or switched them")]
    public async Task WithNoRowHeldNothingIsRegistered()
    {
        await using var feature = new DataBroadcastSettingsFeature();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync();
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            ["postalCode", "prefecture", "opensAutomatically", "allowsCommunication", "handsTheReceiverId", "allowsHybridcast", "playsSounds", "changedAt", "switchesChangedAt"],
            data.EnumerateObject().Select(field => field.Name).ToArray());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("postalCode").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("prefecture").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("changedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("switchesChangedAt").ValueKind);
        Assert.False(data.GetProperty("opensAutomatically").GetBoolean());
        Assert.False(data.GetProperty("allowsCommunication").GetBoolean());
        Assert.False(data.GetProperty("handsTheReceiverId").GetBoolean());
        Assert.False(data.GetProperty("allowsHybridcast").GetBoolean());
        Assert.True(data.GetProperty("playsSounds").GetBoolean());
        Assert.Equal(0, feature.Settings.Saves);
    }

    [Fact(DisplayName = "BR-BD-016: the switches are read as they are held, whatever cookie the browser carries")]
    public async Task TheSwitchesAreReadAsHeld()
    {
        await using var feature = new DataBroadcastSettingsFeature();
        feature.Settings.Hold(new DataBroadcastSwitches(true, true, true, true, false));
        feature.Client.DefaultRequestHeaders.Add(
            Microsoft.Net.Http.Headers.HeaderNames.Cookie,
            "vela-data-broadcast-auto-open=waits; vela-data-broadcast-network=refuses; vela-data-broadcast-receiver-id=keeps; vela-data-broadcast-hybridcast=refuses; vela-data-broadcast-sounds=plays");

        (_, JsonElement body) = await feature.GetAsync();
        JsonElement data = body.GetProperty("data");

        Assert.True(data.GetProperty("opensAutomatically").GetBoolean());
        Assert.True(data.GetProperty("allowsCommunication").GetBoolean());
        Assert.True(data.GetProperty("handsTheReceiverId").GetBoolean());
        Assert.True(data.GetProperty("allowsHybridcast").GetBoolean());
        Assert.False(data.GetProperty("playsSounds").GetBoolean());
    }

    [Fact(DisplayName = "BR-BA-001: the settings are not read without a session")]
    public async Task TheSettingsAreNotReadWithoutASession()
    {
        await using DataBroadcastSettingsFeature feature = new();
        using HttpClient anonymous = feature.Built.WithTestScheme().CreateClient();

        using HttpResponseMessage read = await anonymous.GetAsync(new Uri(DataBroadcastSettingsFeature.Path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, read.StatusCode);
        Assert.Equal(0, feature.Settings.Saves);
    }
}

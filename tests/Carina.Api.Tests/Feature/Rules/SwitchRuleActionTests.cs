using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Rules;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Rules;

[Trait("Category", "Feature")]
public sealed class SwitchRuleActionTests
{
    [Theory]
    [InlineData(false, "off", "1")]
    [InlineData(true, "on", "0")]
    public async Task ASwitchByHandIsWrittenDownWithTheRuleWhichWayItWentAndHowManyReservationsCameBack(
        bool enabled,
        string switched,
        string withdrawn)
    {
        await using var feature = new RuleFeature();
        feature.Collected();
        Rule written = feature.Written(enabled: !enabled);
        feature.Booked(feature.Announced(1), written.Id);

        await feature.PatchAsync($"/api/rules/{written.Id.Value}/enabled", new { enabled });

        SaidLine line = Assert.Single(feature.Heard.By<RuleService>());

        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(written.Id.Value.ToString(), line.Only("Rule"));
        Assert.Equal(switched, line.Only("Switch"));
        Assert.Equal(withdrawn, line.Only("Withdrawn"));
    }

    [Fact]
    public async Task SwitchingARuleOffPullsWhatItMadeBackAndSaysHowMuchCameBack()
    {
        await using var feature = new RuleFeature();
        feature.Collected();
        Rule written = feature.Written();
        feature.Booked(feature.Announced(1), written.Id);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(
            $"/api/rules/{written.Id.Value}/enabled",
            new { enabled = false });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(body.GetProperty("data").GetProperty("rule").GetProperty("enabled").GetBoolean());
        Assert.Equal(1, body.GetProperty("data").GetProperty("withdrawn").GetInt32());
        Assert.Empty(feature.Reservations.Held);
    }

    [Fact]
    public async Task SwitchingARuleOnLeavesTheReservationsAloneAndSaysNothingCameBack()
    {
        await using var feature = new RuleFeature();
        feature.Collected();
        Rule written = feature.Written(enabled: false);
        feature.Booked(feature.Announced(1), written.Id);

        (HttpStatusCode status, JsonElement body) = await feature.PatchAsync(
            $"/api/rules/{written.Id.Value}/enabled",
            new { enabled = true });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("data").GetProperty("rule").GetProperty("enabled").GetBoolean());
        Assert.Equal(0, body.GetProperty("data").GetProperty("withdrawn").GetInt32());
        Assert.Single(feature.Reservations.Held);
    }

    [Fact]
    public async Task ASwitchThatSaysNeitherOnNorOffIsRefused()
    {
        await using var feature = new RuleFeature();
        Rule written = feature.Written();

        (HttpStatusCode status, _) = await feature.PatchAsync(
            $"/api/rules/{written.Id.Value}/enabled",
            new { });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.True(feature.Rules.Rules[0].Enabled);
    }
}

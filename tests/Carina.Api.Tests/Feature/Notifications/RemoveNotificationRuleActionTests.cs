using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Notifications;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Notifications;

[Trait("Category", "Feature")]
public sealed class RemoveNotificationRuleActionTests
{
    [Theory(DisplayName = "BR-NA-001: A caller who has not signed in is refused by every endpoint of the notifications")]
    [InlineData("DELETE", NotificationGuard.OneRule)]
    public async Task ACallerWhoHasNotSignedInIsRefused(string method, string path)
        => await NotificationGuard.ACallerWhoHasNotSignedInIsRefusedAsync(method, path);

    [Theory(DisplayName = "BR-NA-002: A write that names no origin is refused")]
    [InlineData("DELETE", NotificationGuard.OneRule)]
    public async Task AWriteNamingNoOriginIsRefused(string method, string path)
        => await NotificationGuard.AWriteNamingNoOriginIsRefusedAsync(method, path);

    [Theory(DisplayName = "BR-NA-002: A write that names another origin is refused")]
    [InlineData("DELETE", NotificationGuard.OneRule)]
    public async Task AWriteNamingAnotherOriginIsRefused(string method, string path)
        => await NotificationGuard.AWriteNamingAnotherOriginIsRefusedAsync(method, path);

    [Theory(DisplayName = "BR-NA-002: A write that carries a form and not JSON is refused")]
    [InlineData("DELETE", NotificationGuard.OneRule)]
    public async Task AWriteCarryingAFormIsRefused(string method, string path)
        => await NotificationGuard.AWriteCarryingAFormIsRefusedAsync(method, path);

    [Fact(DisplayName = "A set of rules is removed once, and the destinations it told stay")]
    public async Task ARuleIsRemovedOnce()
    {
        await using NotificationFeature feature = new();
        await feature.RegisteredAsync();
        Guid usual = Assert.Single(feature.HeldRules.Rules).Id.Value;

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync(NotificationFeature.RuleOf(usual));
        (HttpStatusCode again, _) = await feature.DeleteAsync(NotificationFeature.RuleOf(usual));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(usual, body.GetProperty("data").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, again);
        Assert.Empty(feature.HeldRules.Rules);
        Assert.Single(feature.HeldDestinations.Destinations);
    }


    [Fact(DisplayName = "removing a set of rules is written down once as information by id, and removing one that is not held says nothing")]
    public async Task RemovingASetOfRulesIsWrittenDown()
    {
        RecordedStartup heard = new();
        await using NotificationFeature feature = new(heard: heard);
        await feature.RegisteredAsync();
        NotificationRule usual = Assert.Single(feature.HeldRules.Rules);

        (HttpStatusCode unknown, _) = await feature.DeleteAsync(NotificationFeature.RuleOf(Guid.NewGuid()));
        (HttpStatusCode removed, _) = await feature.DeleteAsync(NotificationFeature.RuleOf(usual.Id.Value));

        Assert.Equal(HttpStatusCode.NotFound, unknown);
        Assert.Equal(HttpStatusCode.OK, removed);
        SaidLine said = Assert.Single(heard.By<NotificationRuleService>());
        Assert.Equal(LogLevel.Information, said.Level);
        Assert.Empty(said.Thrown);
        Assert.Contains("was removed", said.Text, StringComparison.Ordinal);
        Assert.Equal(usual.Id.Value.ToString(), said.Only("Rule"));
    }
}

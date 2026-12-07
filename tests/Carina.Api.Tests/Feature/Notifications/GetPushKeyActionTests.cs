using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Notifications;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Notifications;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Carina.Api.Tests.Feature.Notifications;

[Trait("Category", "Feature")]
public sealed class GetPushKeyActionTests
{
    [Theory(DisplayName = "BR-NA-001: A caller who has not signed in is refused by every endpoint of the notifications")]
    [InlineData("GET", NotificationFeature.PushKey)]
    public async Task ACallerWhoHasNotSignedInIsRefused(string method, string path)
        => await NotificationGuard.ACallerWhoHasNotSignedInIsRefusedAsync(method, path);

    [Theory(DisplayName = "BR-NA-002: A read from another origin is left alone")]
    [InlineData("GET", NotificationFeature.PushKey)]
    public async Task AReadFromAnotherOriginIsLeftAlone(string method, string path)
        => await NotificationGuard.AReadFromAnotherOriginIsLeftAloneAsync(method, path);

    [Fact(DisplayName = "D-11: The key browsers subscribe with is an uncompressed P-256 point in base64url, the same each time, whether or not the public origin is named")]
    public async Task TheKeyBrowsersSubscribeWithIsServed()
    {
        await using NotificationFeature named = new(NotificationFeature.Screens);
        await using NotificationFeature unnamed = new();

        (HttpStatusCode first, JsonElement once) = await named.GetAsync(NotificationFeature.PushKey);
        (HttpStatusCode second, JsonElement again) = await named.GetAsync(NotificationFeature.PushKey);
        (HttpStatusCode third, JsonElement elsewhere) = await unnamed.GetAsync(NotificationFeature.PushKey);

        Assert.Equal(HttpStatusCode.OK, first);
        Assert.Equal(HttpStatusCode.OK, second);
        Assert.Equal(HttpStatusCode.OK, third);
        string written = once.GetProperty("data").GetProperty("publicKey").GetString()!;
        byte[] point = Base64Url.DecodeFromChars(written);
        Assert.Equal(65, point.Length);
        Assert.Equal(0x04, point[0]);
        Assert.DoesNotContain('=', written);
        Assert.Equal(written, again.GetProperty("data").GetProperty("publicKey").GetString());
        Assert.Equal(written, elsewhere.GetProperty("data").GetProperty("publicKey").GetString());
    }

    [Fact(DisplayName = "D-11: Where the key this server signs with cannot be read, it is not served, a trial of a browser is refused without sending, and the file is left as it was")]
    public async Task WhereTheServerKeyCannotBeReadNothingIsSentToABrowser()
    {
        DirectoryInfo kept = Directory.CreateTempSubdirectory("carina-push-key-");
        string file = Path.Combine(kept.FullName, PushServerKey.FileName);
        await File.WriteAllTextAsync(file, "not a key");

        try
        {
            await using NotificationFeature feature = new(
                NotificationFeature.Screens,
                also: services => services.AddSingleton(
                    new PushServerKey(Options.Create(new SealingKeyOptions { Directory = kept.FullName }))));
            using PushReceiver browser = new();
            Guid id = await feature.SubscribedAsync(browser);

            (HttpStatusCode served, JsonElement refusal) = await feature.GetAsync(NotificationFeature.PushKey);
            (HttpStatusCode tried, _) = await feature.PostAsync(NotificationFeature.TrialOf(id));

            Assert.Equal(HttpStatusCode.Conflict, served);
            Assert.False(refusal.GetProperty("status").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict, tried);
            Assert.Empty(feature.End.Heard);
            Assert.Equal("not a key", await File.ReadAllTextAsync(file));
        }
        finally
        {
            kept.Delete(recursive: true);
        }
    }


    [Fact(DisplayName = "D-11: where the key this server signs with cannot be read, serving it and a trial of a browser each say so as a warning that carries why, and a trial names the browser by id")]
    public async Task WhereTheServerKeyCannotBeReadTheRefusalsSayWhy()
    {
        DirectoryInfo kept = Directory.CreateTempSubdirectory("carina-push-key-");
        await File.WriteAllTextAsync(Path.Combine(kept.FullName, PushServerKey.FileName), "not a key");

        try
        {
            RecordedStartup heard = new();
            await using NotificationFeature feature = new(
                NotificationFeature.Screens,
                heard: heard,
                also: services => services.AddSingleton(
                    new PushServerKey(Options.Create(new SealingKeyOptions { Directory = kept.FullName }))));
            using PushReceiver browser = new();
            Guid id = await feature.SubscribedAsync(browser);

            await feature.GetAsync(NotificationFeature.PushKey);
            await feature.PostAsync(NotificationFeature.TrialOf(id));

            SaidLine served = Assert.Single(heard.By<NotificationPushService>(LogLevel.Warning));
            SaidLine tried = Assert.Single(heard.By<NotificationDestinationService>(LogLevel.Warning));
            Assert.Contains("server key cannot be read", served.Text, StringComparison.Ordinal);
            Assert.NotEmpty(served.Thrown);
            Assert.Contains("server key cannot be read", tried.Text, StringComparison.Ordinal);
            Assert.NotEmpty(tried.Thrown);
            Assert.Equal(id.ToString(), tried.Only("Destination"));
            Assert.DoesNotContain("made-up", served.Text + tried.Text + served.Thrown + tried.Thrown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not a key", served.Thrown + tried.Thrown, StringComparison.Ordinal);
        }
        finally
        {
            kept.Delete(recursive: true);
        }
    }

    [Fact(DisplayName = "D-11: a key that can be read is served without a line")]
    public async Task AKeyThatCanBeReadIsServedWithoutALine()
    {
        RecordedStartup heard = new();
        await using NotificationFeature feature = new(NotificationFeature.Screens, heard: heard);

        (HttpStatusCode served, _) = await feature.GetAsync(NotificationFeature.PushKey);

        Assert.Equal(HttpStatusCode.OK, served);
        Assert.Empty(heard.By<NotificationPushService>());
    }
}

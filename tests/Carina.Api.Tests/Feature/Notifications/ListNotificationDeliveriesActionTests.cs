using System.Net;
using System.Text;
using System.Text.Json;

using Carina.Domain.Notifications;
using Carina.Infrastructure.Notifications;
using Carina.TestSupport;

using Microsoft.Extensions.Options;

namespace Carina.Api.Tests.Feature.Notifications;

[Trait("Category", "Feature")]
public sealed class ListNotificationDeliveriesActionTests
{
    [Theory(DisplayName = "BR-NA-001: A caller who has not signed in is refused by every endpoint of the notifications")]
    [InlineData("GET", $"{NotificationFeature.Deliveries}?destinationId=00000000-0000-0000-0000-000000000001")]
    public async Task ACallerWhoHasNotSignedInIsRefused(string method, string path)
        => await NotificationGuard.ACallerWhoHasNotSignedInIsRefusedAsync(method, path);

    [Theory(DisplayName = "BR-NA-002: A read from another origin is left alone")]
    [InlineData("GET", $"{NotificationFeature.Deliveries}?destinationId=00000000-0000-0000-0000-000000000001")]
    public async Task AReadFromAnotherOriginIsLeftAlone(string method, string path)
        => await NotificationGuard.AReadFromAnotherOriginIsLeftAloneAsync(method, path);

    [Fact(DisplayName = "FR: The latest deliveries of one destination are answered newest first with when, what, the state and the word for the failure")]
    public async Task TheLatestDeliveriesOfOneDestinationAreAnsweredNewestFirst()
    {
        await using NotificationFeature feature = new();
        Guid livingRoom = await feature.RegisteredAsync();
        Guid study = await feature.RegisteredAsync("書斎", NotificationFeature.DiscordUrl);
        NoticeOnItsWay sent = feature.Waiting(livingRoom, NoticeKind.RecordingCompleted, NotificationFeature.Noon.AddMinutes(-20));
        sent.Delivery.Deliver(NotificationFeature.Noon.AddMinutes(-19));
        NoticeOnItsWay failed = feature.Waiting(livingRoom, NoticeKind.EncodeFailed, NotificationFeature.Noon.AddMinutes(-10));
        failed.Delivery.Fail(NoticeFailure.ServerFailed, NotificationFeature.Noon.AddMinutes(-9));
        feature.Waiting(study, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-5));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync(Of(livingRoom));

        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement data = body.GetProperty("data");
        Assert.Equal(50, data.GetProperty("perPage").GetInt32());
        JsonElement[] items = [.. data.GetProperty("items").EnumerateArray()];
        Assert.Equal(2, items.Length);
        Assert.Equal(failed.Delivery.Id.Value, items[0].GetProperty("id").GetGuid());
        Assert.Equal(livingRoom, items[0].GetProperty("destinationId").GetGuid());
        Assert.Equal("encodeFailed", items[0].GetProperty("kind").GetString());
        Assert.Equal("録画に失敗しました", items[0].GetProperty("title").GetString());
        Assert.Equal(NotificationFeature.Noon.AddMinutes(-10), items[0].GetProperty("occurredAt").GetDateTime().ToUniversalTime());
        Assert.Equal("failed", items[0].GetProperty("state").GetString());
        Assert.Equal(1, items[0].GetProperty("attempts").GetInt32());
        Assert.Equal("serverFailed", items[0].GetProperty("failure").GetString());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("sentAt").ValueKind);
        Assert.Equal(NotificationFeature.Noon.AddMinutes(-9).AddSeconds(30), items[0].GetProperty("nextAttemptAt").GetDateTime().ToUniversalTime());
        Assert.Equal(sent.Delivery.Id.Value, items[1].GetProperty("id").GetGuid());
        Assert.Equal("sent", items[1].GetProperty("state").GetString());
        Assert.Equal(NotificationFeature.Noon.AddMinutes(-19), items[1].GetProperty("sentAt").GetDateTime().ToUniversalTime());
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("failure").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("next").ValueKind);
    }

    [Fact(DisplayName = "FR-002: a page answers where the next one starts while older deliveries are left, and following it walks every delivery once, newest first, to a last page that answers none")]
    public async Task FollowingTheNextOfEachPageWalksEveryDeliveryOnce()
    {
        await using NotificationFeature feature = new();
        Guid destination = await feature.RegisteredAsync();
        Guid other = await feature.RegisteredAsync("書斎", NotificationFeature.DiscordUrl);
        List<NoticeOnItsWay> held = [];

        foreach (int minute in Enumerable.Range(0, 5))
        {
            held.Add(feature.Waiting(destination, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-minute / 2)));
            feature.Waiting(other, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-minute));
        }

        List<JsonElement> pages = [];
        string path = Of(destination) + "&perPage=2";

        while (pages.Count < 5)
        {
            (HttpStatusCode status, JsonElement body) = await feature.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, status);
            pages.Add(body.GetProperty("data"));

            if (pages[^1].GetProperty("next").GetString() is not { } next)
            {
                break;
            }

            path = Of(destination) + "&perPage=2&after=" + Uri.EscapeDataString(next);
        }

        Assert.Equal(3, pages.Count);
        Assert.Equal([2, 2, 1], pages.Select(page => page.GetProperty("items").GetArrayLength()));
        Assert.Equal(JsonValueKind.Null, pages[^1].GetProperty("next").ValueKind);
        Assert.Equal(
            held
                .OrderByDescending(row => row.Notice.OccurredAt)
                .ThenByDescending(row => row.Delivery.Id.Value)
                .Select(row => row.Delivery.Id.Value),
            pages.SelectMany(page => page.GetProperty("items").EnumerateArray()).Select(item => item.GetProperty("id").GetGuid()));
    }

    [Fact(DisplayName = "FR-002: asked for by no destination, the deliveries of every destination are answered in one order, each naming where it went, and following the next walks them all once across destinations")]
    public async Task TheDeliveriesOfEveryDestinationAreWalkedInOneOrder()
    {
        await using NotificationFeature feature = new();
        Guid livingRoom = await feature.RegisteredAsync();
        Guid study = await feature.RegisteredAsync("書斎", NotificationFeature.DiscordUrl);
        List<NoticeOnItsWay> held = [];

        foreach (int minute in Enumerable.Range(0, 5))
        {
            held.Add(feature.Waiting(livingRoom, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-minute)));
            held.Add(feature.Waiting(study, NoticeKind.EncodeFailed, NotificationFeature.Noon.AddMinutes(-minute)));
        }

        List<JsonElement> pages = [];
        string path = NotificationFeature.Deliveries + "?perPage=3";

        while (pages.Count < 10)
        {
            (HttpStatusCode status, JsonElement body) = await feature.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, status);
            pages.Add(body.GetProperty("data"));

            if (pages[^1].GetProperty("next").GetString() is not { } next)
            {
                break;
            }

            path = NotificationFeature.Deliveries + "?perPage=3&after=" + Uri.EscapeDataString(next);
        }

        JsonElement[] items = [.. pages.SelectMany(page => page.GetProperty("items").EnumerateArray())];

        Assert.Equal([3, 3, 3, 1], pages.Select(page => page.GetProperty("items").GetArrayLength()));
        Assert.Equal(
            held
                .OrderByDescending(row => row.Notice.OccurredAt)
                .ThenByDescending(row => row.Delivery.Id.Value)
                .Select(row => row.Delivery.Id.Value),
            items.Select(item => item.GetProperty("id").GetGuid()));
        Assert.Equal(
            held.ToDictionary(row => row.Delivery.Id.Value, row => row.Delivery.DestinationId.Value),
            items.ToDictionary(item => item.GetProperty("id").GetGuid(), item => item.GetProperty("destinationId").GetGuid()));
    }

    [Fact(DisplayName = "FR-002: a delivery recorded after the first page was read is not answered again on the pages after it")]
    public async Task ADeliveryRecordedAfterTheFirstPageIsNotAnsweredOnThePagesAfterIt()
    {
        await using NotificationFeature feature = new();
        Guid destination = await feature.RegisteredAsync();
        NoticeOnItsWay older = feature.Waiting(destination, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-3));
        feature.Waiting(destination, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-2));
        feature.Waiting(destination, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-1));

        (HttpStatusCode _, JsonElement first) = await feature.GetAsync(Of(destination) + "&perPage=2");
        NoticeOnItsWay latest = feature.Waiting(destination, NoticeKind.RecordingFailed, NotificationFeature.Noon);
        string next = first.GetProperty("data").GetProperty("next").GetString()!;
        (HttpStatusCode status, JsonElement second) = await feature.GetAsync(
            Of(destination) + "&perPage=2&after=" + Uri.EscapeDataString(next));

        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement item = Assert.Single(second.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal(older.Delivery.Id.Value, item.GetProperty("id").GetGuid());
        Assert.NotEqual(latest.Delivery.Id.Value, item.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("data").GetProperty("next").ValueKind);
    }

    [Theory(DisplayName = "FR-002: a position that was not answered as the next of a page is refused as a request the endpoint cannot read")]
    [InlineData("not-a-position")]
    [InlineData("%25%25%25")]
    [InlineData("MjoxOjI6Mw")]
    public async Task APositionThatWasNotAnsweredAsTheNextOfAPageIsRefused(string after)
    {
        await using NotificationFeature feature = new();
        Guid destination = await feature.RegisteredAsync();
        feature.Waiting(destination);

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync(Of(destination) + "&after=" + after);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Contains("next", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "FR: At most fifty deliveries of a destination are answered, and a page size above fifty is cut down to it and answered as the size that was used")]
    [InlineData("", 50, 50)]
    [InlineData("&perPage=3", 3, 3)]
    [InlineData("&perPage=200", 50, 50)]
    [InlineData("&perPage=0", 50, 50)]
    public async Task AtMostFiftyDeliveriesAreAnswered(string asked, int size, int answered)
    {
        await using NotificationFeature feature = new();
        Guid destination = await feature.RegisteredAsync();

        foreach (int minute in Enumerable.Range(1, 60))
        {
            feature.Waiting(destination, NoticeKind.RecordingFailed, NotificationFeature.Noon.AddMinutes(-minute));
        }

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync(Of(destination) + asked);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(size, body.GetProperty("data").GetProperty("perPage").GetInt32());
        Assert.Equal(answered, body.GetProperty("data").GetProperty("items").GetArrayLength());
    }

    [Theory(DisplayName = "FR: A destination named by something that is not the UUID of one is refused")]
    [InlineData("?destinationId=00000000-0000-0000-0000-000000000000")]
    [InlineData("?destinationId=not-an-id")]
    public async Task DeliveriesAskedForWithoutADestinationAreRefused(string asked)
    {
        await using NotificationFeature feature = new();
        await feature.RegisteredAsync();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync(NotificationFeature.Deliveries + asked);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
    }

    [Fact(DisplayName = "FR: The deliveries of a destination that is not held are not found")]
    public async Task TheDeliveriesOfAnUnknownDestinationAreNotFound()
    {
        await using NotificationFeature feature = new();
        await feature.RegisteredAsync();

        (HttpStatusCode status, JsonElement _) = await feature.GetAsync(Of(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact(DisplayName = "BR-NA-003: The record of deliveries carries neither the address of the destination nor anything the other side answered")]
    public async Task TheRecordOfDeliveriesCarriesNoAddress()
    {
        await using NotificationFeature feature = new();
        Guid destination = await feature.RegisteredAsync();
        NoticeOnItsWay refused = feature.Waiting(destination);
        refused.Delivery.GiveUp(NoticeFailure.Rejected);

        using HttpResponseMessage response = await feature.Client.GetAsync(new Uri(Of(destination), UriKind.Relative));
        string text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"rejected\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain(NotificationFeature.Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("hooks.slack.com", text, StringComparison.Ordinal);
        Assert.DoesNotContain("url", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "D-11: A notice goes to a browser encrypted, naming the notice and the screen to open, and the delivery is recorded as sent")]
    public async Task ANoticeGoesToABrowserEncrypted()
    {
        await using NotificationFeature feature = new(NotificationFeature.Screens);
        using PushReceiver browser = new();
        Guid id = await feature.SubscribedAsync(browser);
        feature.End.Status = 201;
        NoticeOnItsWay waiting = feature.Waiting(id);

        NotificationDeliveries passed = await feature.PassAsync();
        (HttpStatusCode status, JsonElement record) = await feature.GetAsync($"{NotificationFeature.Deliveries}?destinationId={id}");

        Assert.Equal(1, passed.Sent);
        HeardWebhookCall heard = Assert.Single(feature.End.Heard);
        Assert.Equal("86400", heard.Said("TTL"));
        Assert.Equal("normal", heard.Said("Urgency"));
        Assert.True(VapidReading.Of(heard.Said("Authorization")!).Signed);
        using JsonDocument said = JsonDocument.Parse(browser.Open(heard.Sent));
        Assert.Equal("録画に失敗しました", said.RootElement.GetProperty("title").GetString());
        Assert.Equal("作り物の番組", said.RootElement.GetProperty("body").GetString());
        Assert.Equal("/", said.RootElement.GetProperty("path").GetString());
        Assert.Equal(waiting.Notice.Id.Value, said.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, status);
        AssertNothingOf(browser, record.GetRawText());
        Assert.DoesNotContain("fcm.googleapis.com", record.GetRawText(), StringComparison.Ordinal);
        NotificationDestination held = Assert.Single(feature.HeldDestinations.Destinations);
        Assert.NotNull(held.LastResultAt);
        Assert.Null(held.LastFailure);
    }

    private static string Of(Guid destination) => $"{NotificationFeature.Deliveries}?destinationId={destination}";

    private static void AssertNothingOf(PushReceiver browser, string text)
    {
        Assert.DoesNotContain("made-up-registration", text, StringComparison.Ordinal);
        Assert.DoesNotContain("googleapis", text, StringComparison.Ordinal);
        Assert.DoesNotContain("mozilla", text, StringComparison.Ordinal);
        Assert.DoesNotContain(browser.KeyAsWritten, text, StringComparison.Ordinal);
        Assert.DoesNotContain(browser.SecretAsWritten, text, StringComparison.Ordinal);
        Assert.DoesNotContain("p256dh", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("endpoint", text, StringComparison.OrdinalIgnoreCase);
    }
}

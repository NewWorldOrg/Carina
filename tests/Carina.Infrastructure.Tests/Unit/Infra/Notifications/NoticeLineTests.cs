using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using Carina.Domain.Notifications;
using Carina.Infrastructure.Notifications;
using Carina.Infrastructure.Tests.Fixtures.DataBroadcast;
using Carina.Infrastructure.Tests.Notifications;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Notifications;

[Trait("Category", "Unit")]
public sealed class NoticeLineTests : IDisposable
{
    private const string Token = "vapid t=made-up.token.parts, k=made-up-key";

    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("""{"said":"録画が終わりました"}""");

    private static readonly byte[] Content = Encoding.UTF8.GetBytes("""{"title":"録画が終わりました","body":"作り物の番組","path":"/recordings","id":null}""");

    private readonly PushReceiver receiver = new();

    [Fact(DisplayName = "BR-NS-001: a notice is posted as JSON over TLS to the path of the webhook, and a 2xx is taken")]
    public async Task ANoticeIsPostedAsJsonAndA2xxIsTaken()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        HeardRequest heard = Assert.Single(rig.Server.Heard);
        Assert.Equal(NoticeAnswer.Taken, answer);
        Assert.True(answer.IsTaken);
        Assert.Equal("POST", heard.Method);
        Assert.Equal("/services/T0000/B0000/made-up-token-wxyz", heard.Target);
        Assert.Equal("application/json", heard.Headers["Content-Type"]);
        Assert.Equal("Carina/0.0.0-test", heard.Headers["User-Agent"]);
        Assert.Equal(Payload, heard.Body);
        Assert.False(heard.Headers.ContainsKey("Cookie"));
        Assert.Equal(new IPEndPoint(WebhookRig.Public, 443), Assert.Single(rig.Network.Connected));
    }

    [Theory(DisplayName = "BR-NS-001: a 204 and a 201 are taken as well")]
    [InlineData(201)]
    [InlineData(204)]
    public async Task AnyStatusInThe200sIsTaken(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(status, []));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Discord, Payload, CancellationToken.None);

        Assert.Equal(NoticeAnswer.Taken, answer);
    }

    [Theory(DisplayName = "BR-NS-001: a redirect is a rejection and is not followed, wherever it points")]
    [InlineData(301, "https://hooks.slack.com/services/elsewhere")]
    [InlineData(302, "http://127.0.0.1/")]
    [InlineData(303, "https://discord.com/api/webhooks/9/other")]
    [InlineData(307, "https://carina.example/api/health")]
    [InlineData(308, "/services/T0000/B0000/another")]
    public async Task ARedirectIsARejectionAndIsNotFollowed(int status, string location)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(status, [], $"Location: {location}"));
        rig.Network.Names["carina.example"] = [WebhookRig.Public];

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(NoticeAnswer.Failed(NoticeFailure.Rejected) with { Status = status }, answer);
        Assert.Single(rig.Server.Heard);
        Assert.Single(rig.Network.Connected);
    }

    [Theory(DisplayName = "BR-NS-002: a 401, a 403, a 404 and a 410 are a rejection that says the address is gone")]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(410)]
    public async Task ARejectionOfTheAddressSaysTheAddressIsGone(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(status, "no_service"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.Rejected, true, null) { Status = status }, answer);
    }

    [Theory(DisplayName = "BR-NS-001: any other 4xx is a rejection that leaves the address standing")]
    [InlineData(400)]
    [InlineData(402)]
    [InlineData(405)]
    [InlineData(413)]
    public async Task AnyOther4xxIsARejectionThatLeavesTheAddressStanding(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(status, "invalid_payload"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.Rejected, false, null) { Status = status }, answer);
    }

    [Theory(DisplayName = "BR-NC-001: a 429 carries how long the other end asked to wait, Retry-After before X-RateLimit-Reset-After, never more than 10 minutes")]
    [InlineData("Retry-After: 7", 7.0)]
    [InlineData("X-RateLimit-Reset-After: 1.5", 1.5)]
    [InlineData("Retry-After: 7|X-RateLimit-Reset-After: 90", 7.0)]
    [InlineData("Retry-After: 600", 600.0)]
    [InlineData("Retry-After: 601", 600.0)]
    [InlineData("Retry-After: 86400", 600.0)]
    [InlineData("X-RateLimit-Reset-After: 1e12", 600.0)]
    public async Task A429CarriesHowLongToWait(string headers, double seconds)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(429, [], headers.Split('|')));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Discord, Payload, CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.RateLimited, false, TimeSpan.FromSeconds(seconds)) { Status = 429 }, answer);
    }

    [Theory(DisplayName = "BR-NC-001: a 429 that names no wait, or one that cannot be read, carries none")]
    [InlineData("X-Other: 1")]
    [InlineData("X-RateLimit-Reset-After: soon")]
    [InlineData("X-RateLimit-Reset-After: -3")]
    [InlineData("X-RateLimit-Reset-After: NaN")]
    public async Task A429ThatNamesNoWaitCarriesNone(string header)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(429, [], header));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Discord, Payload, CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.RateLimited, false, null) { Status = 429 }, answer);
    }

    [Theory(DisplayName = "BR-NC-001: a 429 that names a time to come back at carries the wait until then, never more than 10 minutes")]
    [InlineData(90, 90.0)]
    [InlineData(600, 600.0)]
    [InlineData(3600, 600.0)]
    public async Task A429ThatNamesATimeCarriesTheWaitUntilThen(int secondsAhead, double seconds)
    {
        HandTurnedClock clock = new();
        string at = clock.GetUtcNow().AddSeconds(secondsAhead).ToString("R", CultureInfo.InvariantCulture);
        await using WebhookRig rig = new(_ => CannedAnswer.Of(429, [], $"Retry-After: {at}"), clock: clock);

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.RateLimited, false, TimeSpan.FromSeconds(seconds)) { Status = 429 }, answer);
    }

    [Theory(DisplayName = "BR-NC-001: a 429 that names a time already past carries no wait")]
    [InlineData(1)]
    [InlineData(86400)]
    public async Task A429ThatNamesATimeAlreadyPastCarriesNoWait(int secondsAgo)
    {
        HandTurnedClock clock = new();
        string at = clock.GetUtcNow().AddSeconds(-secondsAgo).ToString("R", CultureInfo.InvariantCulture);
        await using WebhookRig rig = new(_ => CannedAnswer.Of(429, [], $"Retry-After: {at}"), clock: clock);

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.RateLimited, false, null) { Status = 429 }, answer);
    }

    [Theory(DisplayName = "BR-NS-001: a 5xx is a failure of the other end")]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    public async Task A5xxIsAFailureOfTheOtherEnd(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(status, "down"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(NoticeAnswer.Failed(NoticeFailure.ServerFailed) with { Status = status }, answer);
    }

    [Fact(DisplayName = "BR-NS-001: a webhook that does not answer within the deadline is timed out")]
    public async Task AWebhookThatDoesNotAnswerInTimeIsTimedOut()
    {
        HandTurnedClock clock = new();
        TaskCompletionSource heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CannedAnswer> never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using WebhookRig rig = new(
            _ =>
            {
                heard.TrySetResult();

                return never.Task;
            },
            NoticeLine.UsualDeadline,
            clock);

        Task<NoticeAnswer> sending = rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);
        await heard.Task.WaitAsync(TimeSpan.FromSeconds(30));
        clock.Turn(NoticeLine.UsualDeadline - TimeSpan.FromTicks(1));
        bool endedEarly = sending.IsCompleted;
        clock.Turn(TimeSpan.FromTicks(1));

        Assert.False(endedEarly);
        Assert.Equal(NoticeAnswer.Failed(NoticeFailure.TimedOut), await sending.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact(DisplayName = "BR-NS-001: the deadline of a notice is 10 seconds")]
    public void TheDeadlineOfANoticeIs10Seconds()
        => Assert.Equal(TimeSpan.FromSeconds(10), NoticeLine.UsualDeadline);

    [Fact(DisplayName = "BR-NS-001: a connection the other end refuses is unreachable")]
    public async Task AConnectionTheOtherEndRefusesIsUnreachable()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));
        rig.Network.Refuses = true;

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(
            (NoticeFailure.Unreachable, false, null, null, NoticeObstacle.CouldNotConnect),
            (answer.Failure, answer.AddressGone, answer.Asked, answer.Status, answer.Obstacle));
        Assert.Contains("SocketException ConnectionRefused", answer.Thrown, StringComparison.Ordinal);
        Assert.Empty(rig.Server.Heard);
    }

    [Fact(DisplayName = "BR-NS-001: a name that does not resolve is unreachable")]
    public async Task ANameThatDoesNotResolveIsUnreachable()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));
        rig.Network.Names.Clear();

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(
            (NoticeFailure.Unreachable, false, null, null, NoticeObstacle.NameNotResolved),
            (answer.Failure, answer.AddressGone, answer.Asked, answer.Status, answer.Obstacle));
        Assert.Contains("SocketException HostNotFound", answer.Thrown, StringComparison.Ordinal);
        Assert.Empty(rig.Network.Connected);
    }

    [Theory(DisplayName = "BR-NT-001: a name that resolves to an address that is not public is not connected to")]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.4.2")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.20.30.40")]
    [InlineData("203.0.113.40,10.0.0.5")]
    public async Task ANameThatResolvesInwardsIsNotConnectedTo(string resolved)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));
        rig.Network.Names[WebhookRig.SlackHost] = [.. resolved.Split(',').Select(IPAddress.Parse)];

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(
            (NoticeFailure.Unreachable, false, null, null, NoticeObstacle.NotAPublicAddress),
            (answer.Failure, answer.AddressGone, answer.Asked, answer.Status, answer.Obstacle));
        Assert.Empty(rig.Network.Connected);
        Assert.Empty(rig.Server.Heard);
    }

    [Fact(DisplayName = "a name that resolves to no address at all is told apart as a name that did not resolve")]
    public async Task ANameThatResolvesToNoAddressIsANameThatDidNotResolve()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));
        rig.Network.Names[WebhookRig.SlackHost] = [];

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal((NoticeFailure.Unreachable, NoticeObstacle.NameNotResolved), (answer.Failure, answer.Obstacle));
        Assert.Empty(rig.Network.Connected);
    }

    [Theory(DisplayName = "BR-NA-003: what an answer says was thrown is built of the names of types and of kinds of failure, and carries no part of the address")]
    [InlineData("refused")]
    [InlineData("unresolved")]
    [InlineData("inwards")]
    [InlineData("untrusted")]
    public async Task WhatAnAnswerSaysWasThrownCarriesNoPartOfTheAddress(string failing)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));
        rig.Network.Refuses = failing is "refused";
        rig.Network.Trusted = failing is "untrusted" ? null : rig.Network.Trusted;

        if (failing is "unresolved")
        {
            rig.Network.Names.Clear();
        }

        if (failing is "inwards")
        {
            rig.Network.Names[WebhookRig.SlackHost] = [IPAddress.Parse("10.0.0.5")];
        }

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.False(answer.IsTaken);
        Assert.Matches("^[A-Za-z]+( [A-Za-z]+)?( < [A-Za-z]+( [A-Za-z]+)?)*$", answer.Thrown);
        Assert.DoesNotContain("slack", answer.Thrown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("made-up", answer.Thrown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("10.0.0.5", answer.Thrown, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-NS-001: a webhook whose certificate is not trusted fails on TLS and hears nothing")]
    public async Task AWebhookWhoseCertificateIsNotTrustedFailsOnTls()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(200, "ok"));
        rig.Network.Trusted = null;

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Slack, Payload, CancellationToken.None);

        Assert.Equal(
            (NoticeFailure.TlsFailed, false, null, null, null),
            (answer.Failure, answer.AddressGone, answer.Asked, answer.Status, answer.Obstacle));
        Assert.Contains(nameof(System.Security.Authentication.AuthenticationException), answer.Thrown, StringComparison.Ordinal);
        Assert.Empty(rig.Server.Heard);
    }

    [Theory(DisplayName = "BR-NS-001: the network of the machine trusts a certificate only when nothing is wrong with it")]
    [InlineData(SslPolicyErrors.None, true)]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch, false)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, false)]
    [InlineData(SslPolicyErrors.RemoteCertificateNotAvailable, false)]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors, false)]
    public void TheNetworkOfTheMachineTrustsOnlyACleanCertificate(SslPolicyErrors errors, bool trusted)
    {
        using X509Certificate2 shown = BroadcasterServerStandIn.SelfSigned(WebhookRig.SlackHost);

        Assert.Equal(trusted, new SystemNoticeNetwork().Trusts(shown, errors));
    }

    [Fact(DisplayName = "BR-NS-001: a send the caller calls off is called off, not timed out")]
    public async Task ASendTheCallerCallsOffIsCalledOff()
    {
        TaskCompletionSource heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<CannedAnswer> never = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using WebhookRig rig = new(
            _ =>
            {
                heard.TrySetResult();

                return never.Task;
            },
            clock: new HandTurnedClock());
        using CancellationTokenSource calledOff = new();

        Task<NoticeAnswer> sending = rig.Line.SendAsync(WebhookRig.Slack, Payload, calledOff.Token);
        await heard.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await calledOff.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact(DisplayName = "RFC 8030 section 5: a message is posted over TLS to the endpoint of the subscription, encrypted as aes128gcm for that browser, and a 201 is taken")]
    public async Task AMessageIsPostedEncryptedToTheEndpoint()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(201, []));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        HeardRequest heard = Assert.Single(rig.Server.Heard);
        Assert.Equal(NoticeAnswer.Taken, answer);
        Assert.Equal("POST", heard.Method);
        Assert.Equal("/fcm/send/made-up-registration", heard.Target);
        Assert.Equal("aes128gcm", heard.Headers["Content-Encoding"]);
        Assert.Equal("application/octet-stream", heard.Headers["Content-Type"]);
        Assert.Equal(Token, heard.Headers["Authorization"]);
        Assert.Equal("Carina/0.0.0-test", heard.Headers["User-Agent"]);
        Assert.False(heard.Headers.ContainsKey("Cookie"));
        Assert.Equal(Content, receiver.Open(heard.Body));
        Assert.Equal(new IPEndPoint(WebhookRig.Public, 443), Assert.Single(rig.Network.Connected));
    }

    [Fact(DisplayName = "RFC 8291 section 4: what goes over the line carries no part of the message in the clear, and two sends of one message differ")]
    public async Task WhatGoesOverTheLineIsNotInTheClear()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(201, []));
        PushSubscription subscription = WebhookRig.Browser(receiver);

        await rig.Line.SendAsync(subscription, Message(PushHandling.Usual), CancellationToken.None);
        await rig.Line.SendAsync(subscription, Message(PushHandling.Usual), CancellationToken.None);

        HeardRequest[] heard = [.. rig.Server.Heard];
        Assert.Equal(2, heard.Length);
        Assert.DoesNotContain("recordings", Encoding.Latin1.GetString(heard[0].Body), StringComparison.Ordinal);
        Assert.DoesNotContain("title", Encoding.Latin1.GetString(heard[0].Body), StringComparison.Ordinal);
        Assert.NotEqual(heard[0].Body, heard[1].Body);
        Assert.Equal(Content, receiver.Open(heard[1].Body));
    }

    [Fact(DisplayName = "RFC 8291 section 4: a browser with other keys cannot open the message")]
    public async Task ABrowserWithOtherKeysCannotOpenTheMessage()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(201, []));
        using PushReceiver another = new();

        await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.ThrowsAny<CryptographicException>(() => another.Open(Assert.Single(rig.Server.Heard).Body));
    }

    [Theory(DisplayName = "D-11: the push service is told how long to keep the message, in whole seconds, and how urgent it is")]
    [InlineData(86_400_000, PushUrgency.Normal, "86400", "normal")]
    [InlineData(1_800_900, PushUrgency.High, "1800", "high")]
    [InlineData(0, PushUrgency.High, "0", "high")]
    public async Task ThePushServiceIsToldTheLifetimeAndTheUrgency(int milliseconds, PushUrgency urgency, string lifetime, string named)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(201, []));
        PushHandling handling = new(TimeSpan.FromMilliseconds(milliseconds), urgency);

        await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(handling), CancellationToken.None);

        HeardRequest heard = Assert.Single(rig.Server.Heard);
        Assert.Equal(lifetime, heard.Headers["TTL"]);
        Assert.Equal(named, heard.Headers["Urgency"]);
    }

    [Theory(DisplayName = "D-11: a 200, a 201, a 202 and a 204 are taken")]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(202)]
    [InlineData(204)]
    public async Task AnyStatusInThe200sFromAPushServiceIsTaken(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(status, []));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(NoticeAnswer.Taken, answer);
    }

    [Theory(DisplayName = "D-11: a 404 and a 410 are a rejection that says the subscription is gone")]
    [InlineData(404)]
    [InlineData(410)]
    public async Task ASubscriptionThePushServiceNoLongerKnowsIsGone(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(status, "gone"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.Rejected, true, null) { Status = status }, answer);
    }

    [Theory(DisplayName = "D-11: a 401, a 403, any other 4xx and a redirect are a rejection that leaves the subscription as it is, and a redirect is not followed")]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(413)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task AnyOtherRejectionLeavesTheSubscriptionAsItIs(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(status, [], "Location: https://fcm.googleapis.com/fcm/send/elsewhere"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(NoticeAnswer.Failed(NoticeFailure.Rejected) with { Status = status }, answer);
        Assert.Single(rig.Server.Heard);
    }

    [Fact(DisplayName = "BR-NC-001: a 429 from a push service says how long it asked to be left alone")]
    public async Task A429SaysHowLongThePushServiceAsked()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(429, [], "Retry-After: 45"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(new NoticeAnswer(NoticeFailure.RateLimited, false, TimeSpan.FromSeconds(45)) { Status = 429 }, answer);
    }

    [Theory(DisplayName = "BR-NS-001: a 5xx from a push service is a failure of its server")]
    [InlineData(500)]
    [InlineData(503)]
    public async Task A5xxIsAFailureOfThePushService(int status)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Text(status, "busy"));

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(NoticeAnswer.Failed(NoticeFailure.ServerFailed) with { Status = status }, answer);
    }

    [Theory(DisplayName = "D-8: a push service whose name resolves to an address that is not public is not connected to")]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.7")]
    [InlineData("192.168.1.20")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    [InlineData("fd00::7")]
    [InlineData("::ffff:10.0.0.7")]
    public async Task APushServiceAtAnAddressThatIsNotPublicIsNotConnectedTo(string address)
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(201, []));
        rig.Network.Names[WebhookRig.PushHost] = [WebhookRig.Public, IPAddress.Parse(address)];

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(
            (NoticeFailure.Unreachable, false, null, null, NoticeObstacle.NotAPublicAddress),
            (answer.Failure, answer.AddressGone, answer.Asked, answer.Status, answer.Obstacle));
        Assert.Empty(rig.Network.Connected);
        Assert.Empty(rig.Server.Heard);
    }

    [Fact(DisplayName = "D-8: a push service that shows a certificate nobody vouches for is a failure of TLS, and nothing is posted")]
    public async Task ACertificateNobodyVouchesForIsAFailureOfTls()
    {
        await using WebhookRig rig = new(_ => CannedAnswer.Of(201, []));
        rig.Network.Trusted = null;

        NoticeAnswer answer = await rig.Line.SendAsync(WebhookRig.Browser(receiver), Message(PushHandling.Usual), CancellationToken.None);

        Assert.Equal(
            (NoticeFailure.TlsFailed, false, null, null, null),
            (answer.Failure, answer.AddressGone, answer.Asked, answer.Status, answer.Obstacle));
        Assert.Contains(nameof(System.Security.Authentication.AuthenticationException), answer.Thrown, StringComparison.Ordinal);
        Assert.Empty(rig.Server.Heard);
    }

    public void Dispose() => receiver.Dispose();

    private static PushMessage Message(PushHandling handling) => new(Content, Token, handling);
}

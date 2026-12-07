using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

using Carina.Domain.Notifications;
using Carina.Infrastructure.Net;

namespace Carina.Infrastructure.Notifications;

public enum NoticeObstacle
{
    NameNotResolved = 1,

    NotAPublicAddress = 2,

    CouldNotConnect = 3,

    BrokeOff = 4,
}

public sealed record NoticeAnswer(NoticeFailure? Failure, bool AddressGone, TimeSpan? Asked)
{
    public static NoticeAnswer Taken { get; } = new(null, false, null);

    public bool IsTaken => Failure is null;

    public int? Status { get; init; }

    public NoticeObstacle? Obstacle { get; init; }

    public string? Thrown { get; init; }

    public static NoticeAnswer Failed(NoticeFailure failure) => new(failure, false, null);
}

public sealed class NoticeLine : IDisposable
{
    public static readonly TimeSpan UsualDeadline = TimeSpan.FromSeconds(10);

    private const string ResetAfter = "X-RateLimit-Reset-After";

    private const string ContentCoding = "aes128gcm";

    private const string NotPublic = "Carina.NotAPublicAddress";

    private static readonly MediaTypeHeaderValue Json = new("application/json");

    private static readonly MediaTypeHeaderValue Octets = new("application/octet-stream");

    private static readonly int[] GoneForAWebhook = [401, 403, 404, 410];

    private static readonly int[] GoneForABrowser = [404, 410];

    private readonly INoticeNetwork network;

    private readonly string userAgent;

    private readonly TimeProvider clock;

    private readonly TimeSpan deadline;

    private readonly HttpMessageInvoker client;

    public NoticeLine(INoticeNetwork network, string userAgent, TimeProvider clock, TimeSpan deadline)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentException.ThrowIfNullOrEmpty(userAgent);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(deadline, TimeSpan.Zero);

        this.network = network;
        this.userAgent = userAgent;
        this.clock = clock;
        this.deadline = deadline;
        client = new HttpMessageInvoker(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                AutomaticDecompression = DecompressionMethods.None,
                PooledConnectionLifetime = TimeSpan.FromMinutes(1),
                ConnectCallback = ConnectAsync,
                SslOptions = new SslClientAuthenticationOptions
                {
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = (_, certificate, _, errors) => network.Trusts(certificate, errors),
                },
            },
            disposeHandler: true);
    }

    public async Task<NoticeAnswer> SendAsync(WebhookUrl webhook, byte[] payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(payload);

        return await PostAsync(() => Request(new Uri(webhook.AddressAsWritten), payload, Json), GoneForAWebhook, cancellationToken);
    }

    public async Task<NoticeAnswer> SendAsync(PushSubscription subscription, PushMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(message);

        return await PostAsync(() => Request(subscription, message), GoneForABrowser, cancellationToken);
    }

    public void Dispose() => client.Dispose();

    private async Task<NoticeAnswer> PostAsync(Func<HttpRequestMessage> written, int[] gone, CancellationToken cancellationToken)
    {
        using CancellationTokenSource running = new(deadline, clock);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, running.Token);

        try
        {
            using HttpRequestMessage request = written();
            using HttpResponseMessage response = await client.SendAsync(request, linked.Token);

            return Answered(response, gone);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return NoticeAnswer.Failed(NoticeFailure.TimedOut);
        }
        catch (Exception failure) when (Named(failure) is { } named)
        {
            return NoticeAnswer.Failed(named) with
            {
                Obstacle = named is NoticeFailure.Unreachable ? ObstacleOf(failure) : null,
                Thrown = Described(failure),
            };
        }
    }

    private static NoticeObstacle ObstacleOf(Exception failure)
    {
        for (Exception? at = failure; at is not null; at = at.InnerException)
        {
            if (at.Data.Contains(NotPublic))
            {
                return NoticeObstacle.NotAPublicAddress;
            }

            if (at is SocketException socket)
            {
                return socket.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain
                    ? NoticeObstacle.NameNotResolved
                    : NoticeObstacle.CouldNotConnect;
            }
        }

        return NoticeObstacle.BrokeOff;
    }

    private static string Described(Exception failure)
    {
        List<string> thrown = [];

        for (Exception? at = failure; at is not null; at = at.InnerException)
        {
            thrown.Add(at switch
            {
                SocketException socket => $"{nameof(SocketException)} {socket.SocketErrorCode}",
                HttpRequestException request => $"{nameof(HttpRequestException)} {request.HttpRequestError}",
                _ => at.GetType().Name,
            });
        }

        return string.Join(" < ", thrown);
    }

    private static NoticeFailure? Named(Exception failure)
    {
        for (Exception? at = failure; at is not null; at = at.InnerException)
        {
            if (at is AuthenticationException)
            {
                return NoticeFailure.TlsFailed;
            }
        }

        return failure is HttpRequestException or IOException or SocketException ? NoticeFailure.Unreachable : null;
    }

    private NoticeAnswer Answered(HttpResponseMessage response, int[] gone)
    {
        int status = (int)response.StatusCode;

        if (gone.Contains(status))
        {
            return new NoticeAnswer(NoticeFailure.Rejected, true, null) { Status = status };
        }

        return status switch
        {
            >= 200 and < 300 => NoticeAnswer.Taken,
            429 => new NoticeAnswer(NoticeFailure.RateLimited, false, Asked(response)) { Status = status },
            >= 500 => NoticeAnswer.Failed(NoticeFailure.ServerFailed) with { Status = status },
            _ => NoticeAnswer.Failed(NoticeFailure.Rejected) with { Status = status },
        };
    }

    private TimeSpan? Asked(HttpResponseMessage response)
    {
        TimeSpan? asked = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - clock.GetUtcNow(),
            _ => ResetAfterOf(response),
        };

        if (asked is not { } wait || wait < TimeSpan.Zero)
        {
            return null;
        }

        return wait > NoticeRetry.LongestWait ? NoticeRetry.LongestWait : wait;
    }

    private static TimeSpan? ResetAfterOf(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(ResetAfter, out IEnumerable<string>? written)
            || !double.TryParse(written.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            || !double.IsFinite(seconds)
            || seconds < 0)
        {
            return null;
        }

        return TimeSpan.FromSeconds(Math.Min(seconds, NoticeRetry.LongestWait.TotalSeconds));
    }

    private HttpRequestMessage Request(Uri at, byte[] payload, MediaTypeHeaderValue type)
    {
        HttpRequestMessage request = new(HttpMethod.Post, at)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent(payload),
        };

        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Content.Headers.ContentType = type;

        return request;
    }

    private HttpRequestMessage Request(PushSubscription subscription, PushMessage message)
    {
        byte[] sealedContent = PushEncryption.Encrypt(
            message.Content,
            Base64Url.DecodeFromChars(subscription.KeyAsWritten),
            Base64Url.DecodeFromChars(subscription.SecretAsWritten));
        HttpRequestMessage request = Request(new Uri(subscription.EndpointAsWritten), sealedContent, Octets);
        long lifetime = (long)message.Handling.Lifetime.TotalSeconds;

        request.Content!.Headers.ContentEncoding.Add(ContentCoding);
        request.Headers.TryAddWithoutValidation("Authorization", message.Authorization);
        request.Headers.TryAddWithoutValidation("TTL", lifetime.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("Urgency", message.Handling.Urgency is PushUrgency.High ? "high" : "normal");

        return request;
    }

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        DnsEndPoint endpoint = context.DnsEndPoint;
        IReadOnlyList<IPAddress> addresses = await AddressesOfAsync(endpoint.Host, cancellationToken);

        if (addresses.Count is 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        if (!addresses.All(address => PublicAddresses.IsPublic(PublicAddresses.Unmapped(address))))
        {
            SocketException inwards = new((int)SocketError.NetworkUnreachable);
            inwards.Data[NotPublic] = true;

            throw inwards;
        }

        SocketException? last = null;

        foreach (IPAddress address in addresses)
        {
            try
            {
                return await network.ConnectAsync(new IPEndPoint(address, endpoint.Port), cancellationToken);
            }
            catch (SocketException failure)
            {
                last = failure;
            }
        }

        throw last ?? new SocketException((int)SocketError.HostUnreachable);
    }

    private async Task<IReadOnlyList<IPAddress>> AddressesOfAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? written))
        {
            return [written];
        }

        try
        {
            return await network.ResolveAsync(host, cancellationToken);
        }
        catch (ArgumentException failure)
        {
            throw new SocketException((int)SocketError.HostNotFound, failure.Message);
        }
    }
}

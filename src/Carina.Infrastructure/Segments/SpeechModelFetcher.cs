using System.Net;

using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed class SpeechModelFetcher : IDisposable
{
    public const string UserAgent = "Carina";

    private const int MostRedirections = 10;

    private const int AtATime = 128 * 1024;

    private readonly SpeechModelDownloadSettings settings;

    private readonly TimeProvider clock;

    private readonly HttpMessageInvoker client;

    public SpeechModelFetcher(SpeechModelDownloadSettings settings, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);

        this.settings = settings;
        this.clock = clock;
        client = new HttpMessageInvoker(
            new SocketsHttpHandler
            {
                ActivityHeadersPropagator = null,
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.None,
                MaxAutomaticRedirections = MostRedirections,
                PooledConnectionLifetime = TimeSpan.FromMinutes(1),
                UseCookies = false,
            },
            disposeHandler: true);
    }

    public async Task<SpeechModelFetched> FetchAsync(SpeechModelFile file, string path, Action<long> received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(received);

        await using SpeechModelPart part = new(path);

        if (part.Open() is { } refused)
        {
            return refused;
        }

        using CancellationTokenSource silence = new(settings.LongestSilence, clock);
        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, silence.Token);

        try
        {
            using HttpRequestMessage request = Request(file);
            using HttpResponseMessage response = await client.SendAsync(request, either.Token);

            if (response.StatusCode is not HttpStatusCode.OK)
            {
                return new SpeechModelFetched(SpeechModelFailure.Unreachable, $"the answer was {(int)response.StatusCode}");
            }

            await using Stream coming = await response.Content.ReadAsStreamAsync(either.Token);

            return await ReceiveAsync(file, coming, part, received, silence, either.Token);
        }
        catch (Exception unreached) when (!cancellationToken.IsCancellationRequested && unreached is HttpRequestException or IOException or OperationCanceledException)
        {
            return new SpeechModelFetched(
                SpeechModelFailure.Unreachable,
                silence.IsCancellationRequested ? $"nothing came for {settings.LongestSilence.TotalSeconds:0} second(s)" : "the connection failed",
                unreached);
        }
    }

    public void Dispose() => client.Dispose();

    private async Task<SpeechModelFetched> ReceiveAsync(
        SpeechModelFile file,
        Stream coming,
        SpeechModelPart part,
        Action<long> received,
        CancellationTokenSource silence,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[AtATime];

        while (true)
        {
            silence.CancelAfter(settings.LongestSilence);

            int read = await coming.ReadAsync(buffer, cancellationToken);

            if (read is 0)
            {
                return part.Finish(file);
            }

            if (part.Written + read > file.Bytes)
            {
                return new SpeechModelFetched(SpeechModelFailure.Damaged, $"more came than its {file.Bytes} byte(s)");
            }

            if (await part.AppendAsync(buffer.AsMemory(0, read), cancellationToken) is { } refused)
            {
                return refused;
            }

            received(part.Written);
        }
    }

    private static HttpRequestMessage Request(SpeechModelFile file)
    {
        HttpRequestMessage request = new(HttpMethod.Get, file.Source);

        request.Headers.UserAgent.ParseAdd(UserAgent);

        return request;
    }
}

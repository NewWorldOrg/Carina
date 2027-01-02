using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

internal sealed record AskedOfTheServer(string Method, string Path, IReadOnlyDictionary<string, string> Headers);

internal sealed class ModelServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);

    private readonly CancellationTokenSource stopping = new();

    private readonly ConcurrentBag<Task> answering = [];

    private readonly Task accepting;

    public ModelServer()
    {
        listener.Start();
        accepting = AcceptAsync();
    }

    public Uri Address => new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");

    public ConcurrentQueue<AskedOfTheServer> Asked { get; } = new();

    public Func<AskedOfTheServer, Stream, CancellationToken, Task> Answer { get; set; } = WholeAsync;

    public int LetGoOf { get; private set; }

    public static async Task WholeAsync(AskedOfTheServer asked, Stream to, CancellationToken cancellationToken)
    {
        byte[] content = MadeUpSpeechModels.Content(asked.Path.TrimStart('/'));

        await HeadAsync(to, 200, cancellationToken, $"Content-Length: {content.Length}");
        await to.WriteAsync(content, cancellationToken);
    }

    public static async Task HeadAsync(Stream to, int status, CancellationToken cancellationToken, params string[] headers)
        => await to.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Said\r\nConnection: close\r\n{string.Concat(headers.Select(header => $"{header}\r\n"))}\r\n"), cancellationToken);

    public static async Task FirstBytesAsync(AskedOfTheServer asked, Stream to, int bytes, CancellationToken cancellationToken)
    {
        byte[] content = MadeUpSpeechModels.Content(asked.Path.TrimStart('/'));

        await HeadAsync(to, 200, cancellationToken, $"Content-Length: {content.Length}");
        await to.WriteAsync(content.AsMemory(0, bytes), cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        listener.Stop();
        await accepting;
        await Task.WhenAll(answering);
        stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                answering.Add(AnswerAsync(await listener.AcceptTcpClientAsync(stopping.Token)));
            }
            catch (Exception stopped) when (stopped is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using TcpClient held = client;

        try
        {
            await using NetworkStream stream = client.GetStream();

            AskedOfTheServer asked = await ReadAsync(stream, stopping.Token);

            Asked.Enqueue(asked);
            await Answer(asked, stream, stopping.Token);
        }
        catch (Exception gone) when (gone is OperationCanceledException or IOException)
        {
            LetGoOf++;
        }
    }

    private static async Task<AskedOfTheServer> ReadAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        StringBuilder head = new();
        byte[] one = new byte[1];

        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one, cancellationToken);
            head.Append((char)one[0]);
        }

        string[] lines = head.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        string[] first = lines[0].Split(' ');

        return new AskedOfTheServer(first[0], first[1], lines.Skip(1).Select(line => line.Split(": ", 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase));
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelFetcherTests : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly TempTree tree = new();

    private readonly ModelServer server = new();

    private readonly HandTurnedClock clock = new();

    private readonly SpeechModelFetcher fetcher;

    private long received;

    public SpeechModelFetcherTests() => fetcher = new SpeechModelFetcher(SpeechModelDownloadSettings.Default, clock);

    private SpeechModelFile File => MadeUpSpeechModels.Of("first", from: server.Address).Files[0];

    private string Part => tree.Under("first-model.bin.part");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        fetcher.Dispose();
        await server.DisposeAsync();
        tree.Dispose();
    }

    [Fact(DisplayName = "BR-CD-039: a file is fetched whole, telling how much has come, and is let go of when done")]
    public async Task AFileIsFetchedWhole()
    {
        SpeechModelFetched fetched = await FetchAsync();

        Assert.Equal(SpeechModelFetched.Whole, fetched);
        Assert.Equal(MadeUpSpeechModels.Content("first-model.bin"), await System.IO.File.ReadAllBytesAsync(Part, Cancel));
        Assert.Equal(File.Bytes, received);
    }

    [Fact(DisplayName = "BR-CD-039: nothing is sent but the request for the file, saying Carina: no cookie, no trace of what the app was doing, nothing else")]
    public async Task NothingIsSentButTheRequest()
    {
        using Activity doing = new Activity("watching").Start();

        await FetchAsync();
        await FetchAsync();

        Assert.Equal(2, server.Asked.Count);
        Assert.All(server.Asked, asked =>
        {
            Assert.Equal(("GET", "/first-model.bin"), (asked.Method, asked.Path));
            Assert.Equal(["Host", "User-Agent"], asked.Headers.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("Carina", asked.Headers["User-Agent"]);
        });
    }

    [Fact(DisplayName = "BR-CD-039: a file the place it is published at hands on to another host is fetched from there")]
    public async Task ARedirectionIsFollowed()
    {
        await using ModelServer elsewhere = new();
        server.Answer = (asked, to, cancel) => ModelServer.HeadAsync(to, 302, cancel, $"Location: {new Uri(elsewhere.Address, asked.Path)}", "Content-Length: 0", "Set-Cookie: seen=1");

        SpeechModelFetched fetched = await FetchAsync();

        Assert.Equal(SpeechModelFetched.Whole, fetched);
        Assert.Single(server.Asked);
        Assert.Equal(["Host", "User-Agent"], Assert.Single(elsewhere.Asked).Headers.Keys.Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "BR-CD-039: an answer that is not the file means it could not be reached")]
    [InlineData(204)]
    [InlineData(206)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task AnAnswerThatIsNotTheFileMeansUnreachable(int status)
    {
        server.Answer = (_, to, cancel) => ModelServer.HeadAsync(to, status, cancel, "Content-Length: 0");

        Assert.Equal(SpeechModelFailure.Unreachable, (await FetchAsync()).Failure);
    }

    [Fact(DisplayName = "BR-CD-039: a host that takes no connection, and one that breaks it off part way, could not be reached")]
    public async Task ABrokenConnectionMeansUnreachable()
    {
        using TcpListener closed = new(IPAddress.Loopback, 0);
        closed.Start();
        Uri nobody = new($"http://127.0.0.1:{((IPEndPoint)closed.LocalEndpoint).Port}/");
        closed.Stop();
        server.Answer = (asked, to, cancel) => ModelServer.FirstBytesAsync(asked, to, 100, cancel);

        SpeechModelFetched refused = await fetcher.FetchAsync(MadeUpSpeechModels.Of("first", from: nobody).Files[0], Part, _ => { }, Cancel);
        SpeechModelFetched broken = await FetchAsync();

        Assert.Equal(SpeechModelFailure.Unreachable, refused.Failure);
        Assert.Equal(SpeechModelFailure.Unreachable, broken.Failure);
        Assert.NotNull(broken.Cause);
    }

    [Theory(DisplayName = "BR-CD-039: sixty seconds without a byte, before the answer or part way through the file, mean it could not be reached")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SixtySecondsWithoutAByteMeanUnreachable(bool partWay)
    {
        server.Answer = async (asked, to, cancel) =>
        {
            if (partWay)
            {
                await ModelServer.FirstBytesAsync(asked, to, 100, cancel);
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
        };

        Task<SpeechModelFetched> fetching = FetchAsync();
        await Eventually.Happens(() => server.Asked.Count is 1 && Interlocked.Read(ref received) == (partWay ? 100 : 0), "the server falls silent");
        clock.Turn(TimeSpan.FromSeconds(59));
        await Task.Yield();
        Assert.False(fetching.IsCompleted);
        clock.Turn(TimeSpan.FromSeconds(60));

        SpeechModelFetched fetched = await fetching.WaitAsync(Eventually.Patience);

        Assert.Equal(SpeechModelFailure.Unreachable, fetched.Failure);
        Assert.Contains("60 second(s)", fetched.Reason, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-039: a file that keeps coming is waited for, however long the whole of it takes")]
    public async Task AFileThatKeepsComingIsWaitedFor()
    {
        using SemaphoreSlim next = new(0);
        byte[] content = MadeUpSpeechModels.Content("first-model.bin");
        server.Answer = async (_, to, cancel) =>
        {
            await ModelServer.HeadAsync(to, 200, cancel, $"Content-Length: {content.Length}");

            foreach (byte[] piece in content.Chunk(1024))
            {
                await next.WaitAsync(cancel);
                await to.WriteAsync(piece, cancel);
            }
        };

        Task<SpeechModelFetched> fetching = FetchAsync();

        for (long came = 0; came < content.Length; came += 1024)
        {
            await Eventually.Happens(() => Interlocked.Read(ref received) == came && clock.Waiting is [{ TotalSeconds: 60 }], "the fetch waits a whole minute for the next piece");
            clock.Turn(TimeSpan.FromSeconds(50));
            next.Release();
        }

        Assert.Equal(SpeechModelFetched.Whole, await fetching.WaitAsync(Eventually.Patience));
        Assert.True(clock.GetUtcNow() - new HandTurnedClock().GetUtcNow() > SpeechModelDownloadSettings.Default.LongestSilence);
    }

    [Fact(DisplayName = "BR-CD-039: more than the file holds is damaged, and is broken off at once instead of being taken to its end")]
    public async Task MoreThanTheFileHoldsIsBrokenOff()
    {
        server.Answer = async (_, to, cancel) =>
        {
            await ModelServer.HeadAsync(to, 200, cancel);

            while (true)
            {
                await to.WriteAsync(new byte[4096], cancel);
            }
        };

        SpeechModelFetched fetched = await FetchAsync();

        Assert.Equal(SpeechModelFailure.Damaged, fetched.Failure);
        Assert.InRange(new FileInfo(Part).Length, 0, File.Bytes);
        await Eventually.Happens(() => server.LetGoOf is 1, "the server is let go of");
    }

    [Theory(DisplayName = "BR-CD-039: a file that ends early, or is as long but holds something else, is damaged")]
    [InlineData(100)]
    [InlineData(0)]
    public async Task AFileThatEndsEarlyOrHoldsSomethingElseIsDamaged(int missing)
    {
        byte[] content = MadeUpSpeechModels.Content("first-model.bin");
        content[10] ^= 1;
        server.Answer = async (_, to, cancel) =>
        {
            await ModelServer.HeadAsync(to, 200, cancel, $"Content-Length: {content.Length - missing}");
            await to.WriteAsync(content.AsMemory(0, content.Length - missing), cancel);
        };

        Assert.Equal(SpeechModelFailure.Damaged, (await FetchAsync()).Failure);
    }

    [Fact(DisplayName = "BR-CD-039: a disk that fills while the file is written says it has no space")]
    public async Task ADiskThatFillsSaysItHasNoSpace()
    {
        System.IO.File.CreateSymbolicLink(Part, "/dev/full");

        SpeechModelFetched fetched = await FetchAsync();

        Assert.Equal(SpeechModelFailure.NoSpace, fetched.Failure);
        Assert.IsAssignableFrom<IOException>(fetched.Cause);
    }

    [Fact(DisplayName = "BR-CD-039: a file that cannot be written is said so before anything is asked for")]
    public async Task AFileThatCannotBeWrittenIsSaidSoBeforeAsking()
    {
        SpeechModelFetched fetched = await fetcher.FetchAsync(File, tree.Under("no such folder", "first-model.bin.part"), _ => { }, Cancel);

        Assert.Equal(SpeechModelFailure.NotWritable, fetched.Failure);
        Assert.Empty(server.Asked);
    }

    [Fact(DisplayName = "BR-CD-039: a fetch given up is no failure of the file")]
    public async Task AFetchGivenUpIsNoFailure()
    {
        using CancellationTokenSource giving = new();
        server.Answer = async (asked, to, cancel) =>
        {
            await ModelServer.FirstBytesAsync(asked, to, 100, cancel);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
        };

        Task<SpeechModelFetched> fetching = FetchAsync(giving.Token);
        await Eventually.Happens(() => Interlocked.Read(ref received) is 100, "the first bytes come");
        await giving.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetching);
    }

    private Task<SpeechModelFetched> FetchAsync(CancellationToken cancellationToken = default)
        => fetcher.FetchAsync(File, Part, bytes => Interlocked.Exchange(ref received, bytes), cancellationToken);
}

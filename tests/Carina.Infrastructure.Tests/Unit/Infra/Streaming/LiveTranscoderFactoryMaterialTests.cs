using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.Versioning;

using Carina.Broadcast.Sections;
using Carina.BroadcastTestSupport;
using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[SupportedOSPlatform("linux")]
[Trait("Category", "Material")]
public sealed class LiveTranscoderFactoryMaterialTests : IDisposable
{
    private const int PacketLength = 188;

    private const int PatPid = 0;

    private const int Unreadable = -1;

    private const int PacketsAtATime = 40;

    private const int LargestStill = 200 * 1024;

    private static readonly TimeSpan Length = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan JoinedPartWay = TimeSpan.FromSeconds(2.3);

    private static readonly TimeSpan LongestProbe = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan LongestToTheFirstPicture = TimeSpan.FromSeconds(2);

    private static readonly ServiceId Service = new(SyntheticBroadcast.SomeProgramNumber);

    private readonly string room = Directory.CreateTempSubdirectory("carina-probe").FullName;

    private readonly TranscodeBudget budget = new(new TranscodeBudgetSettings { AtOnce = 1 });

    public void Dispose() => Directory.Delete(room, recursive: true);

    public static TheoryData<string> Broadcasts => ["measured", "standard definition", "full hd", "dual mono"];

    [Theory]
    [MemberData(nameof(Broadcasts))]
    public async Task TheLiveTranscoderHasReadWhatItsInputCarriesAndWrittenItsFirstPictureSoonAfterTheBroadcastArrives(string broadcast)
    {
        SyntheticBroadcast written = Of(broadcast) with { Length = Length, WithSuperimpose = false };
        byte[] bytes = await File.ReadAllBytesAsync(await written.WriteAsync(Path.Combine(room, "live.m2ts")));
        double bytesPerSecond = bytes.Length / Length.TotalSeconds;
        int joined = (int)(JoinedPartWay.TotalSeconds * bytesPerSecond) / PacketLength * PacketLength;

        LiveTranscoderStart start = await Factory().StartAsync(
            Service,
            LiveProfile.Hd30,
            VideoCodec.H264,
            SoundPlacement.WholeStream(0),
            StreamAttributes.SafeSide,
            CaptionOutlet.Drawn,
            LiveProbe.Thorough,
            CancellationToken.None);

        Assert.True(start.Running, start.Note);

        await using ILiveTranscoder running = start.Transcoder!;
        using CancellationTokenSource stopping = new(TimeSpan.FromSeconds(30));
        Stopwatch since = Stopwatch.StartNew();
        Task feeding = FeedAsync(running.Input, bytes.AsMemory(joined), bytesPerSecond, since, stopping.Token);
        Task<TimeSpan> firstPicture = FirstPictureAsync(running.Output, since, stopping.Token);

        await running.Probed.WaitAsync(stopping.Token);

        TimeSpan probed = since.Elapsed;
        TimeSpan pictured = await firstPicture;

        await stopping.CancelAsync();
        await Quietly(feeding);

        Assert.True(probed <= LongestProbe, $"the input was read for {probed.TotalSeconds:F2} s before decoding started");
        Assert.True(
            pictured <= LongestToTheFirstPicture,
            $"the first picture was written {pictured.TotalSeconds:F2} s after the broadcast began to arrive");
        Assert.True(probed < pictured, "the first picture was written before the input was read");
    }

    [Theory]
    [MemberData(nameof(Broadcasts))]
    public async Task TheLiveTranscoderWritesAStillOfItsFirstPictureAsASmallJpegOnTheBroadcastsOwnClock(string broadcast)
    {
        SyntheticBroadcast written = Of(broadcast) with { Length = Length, WithSuperimpose = false };
        byte[] bytes = await File.ReadAllBytesAsync(await written.WriteAsync(Path.Combine(room, "live.m2ts")));
        double bytesPerSecond = bytes.Length / Length.TotalSeconds;
        int joined = (int)(JoinedPartWay.TotalSeconds * bytesPerSecond) / PacketLength * PacketLength;

        LiveTranscoderStart start = await Factory().StartAsync(
            Service,
            LiveProfile.Hd30,
            VideoCodec.H264,
            SoundPlacement.WholeStream(0),
            StreamAttributes.SafeSide,
            CaptionOutlet.Drawn,
            LiveProbe.Thorough,
            CancellationToken.None);

        Assert.True(start.Running, start.Note);

        await using ILiveTranscoder running = start.Transcoder!;
        using CancellationTokenSource stopping = new(TimeSpan.FromSeconds(30));
        Stopwatch since = Stopwatch.StartNew();
        Task feeding = FeedAsync(running.Input, bytes.AsMemory(joined), bytesPerSecond, since, stopping.Token);
        Task<LivePts> firstPicture = FirstPictureStampAsync(running.Output, stopping.Token);

        LiveStill made = await running.Still.WaitAsync(stopping.Token);
        LivePts pictured = await firstPicture;

        await stopping.CancelAsync();
        await Quietly(feeding);

        Assert.True(made.Frame is not null, made.Note);
        Assert.True(made.Frame.Payload.Length <= LargestStill, $"the still is {made.Frame.Payload.Length} bytes");
        Assert.Equal((640, 360), JpegSize(made.Frame.Payload.Span));
        Assert.InRange(
            (long)made.Frame.Pts.Value - (long)pictured.Value,
            -(long)LivePts.Hertz / 5,
            (long)LivePts.Hertz);
    }

    [Theory]
    [MemberData(nameof(Broadcasts))]
    public async Task ReadingBrieflyABroadcastThatOpensWithItsTablesTheLiveTranscoderOpensEveryOutputAndWritesItsFirstPictureSoonAfterItArrives(
        string broadcast)
    {
        SyntheticBroadcast written = Of(broadcast) with { Length = Length, WithSuperimpose = false };
        byte[] bytes = await File.ReadAllBytesAsync(await written.WriteAsync(Path.Combine(room, "live.m2ts")));
        double bytesPerSecond = bytes.Length / Length.TotalSeconds;
        int joined = (int)(JoinedPartWay.TotalSeconds * bytesPerSecond) / PacketLength * PacketLength;

        LiveTranscoderStart start = await Factory().StartAsync(
            Service,
            LiveProfile.Hd30,
            VideoCodec.H264,
            SoundPlacement.WholeStream(0),
            StreamAttributes.SafeSide,
            CaptionOutlet.Drawn,
            LiveProbe.Brief,
            CancellationToken.None);

        Assert.True(start.Running, start.Note);

        await using ILiveTranscoder running = start.Transcoder!;
        using CancellationTokenSource stopping = new(TimeSpan.FromSeconds(30));
        Stopwatch since = Stopwatch.StartNew();
        Task feeding = FeedAsync(running.Input, WithTheTablesAtTheHead(bytes, joined), bytesPerSecond, since, stopping.Token);
        Task<TimeSpan> firstPicture = FirstPictureAsync(running.Output, since, stopping.Token);

        LiveStill made = await running.Still.WaitAsync(stopping.Token);
        TimeSpan pictured = await firstPicture;
        bool stillWriting = !running.Completion.IsCompleted;

        await stopping.CancelAsync();
        await Quietly(feeding);

        Assert.True(made.Frame is not null, made.Note);
        Assert.True(stillWriting, "the transcoder ended before it was called off, so one of its outputs did not open");
        Assert.True(
            pictured <= LongestToTheFirstPicture,
            $"the first picture was written {pictured.TotalSeconds:F2} s after the broadcast began to arrive");
    }

    [Theory]
    [InlineData(CaptionOutlet.Drawn)]
    [InlineData(CaptionOutlet.None)]
    public async Task ReadingBrieflyFromPartWayWithoutTheTablesTheLiveTranscoderEndsInWordsThatAskForALongerLook(CaptionOutlet captions)
    {
        SyntheticBroadcast written = SyntheticBroadcast.AsMeasured() with { Length = Length, WithSuperimpose = false };
        byte[] bytes = await File.ReadAllBytesAsync(await written.WriteAsync(Path.Combine(room, "live.m2ts")));
        double bytesPerSecond = bytes.Length / Length.TotalSeconds;
        int joined = (int)(JoinedPartWay.TotalSeconds * bytesPerSecond) / PacketLength * PacketLength;

        LiveTranscoderStart start = await Factory().StartAsync(
            Service,
            LiveProfile.Hd30,
            VideoCodec.H264,
            SoundPlacement.WholeStream(0),
            StreamAttributes.SafeSide,
            captions,
            LiveProbe.Brief,
            CancellationToken.None);

        Assert.True(start.Running, start.Note);

        await using ILiveTranscoder running = start.Transcoder!;
        using CancellationTokenSource stopping = new(TimeSpan.FromSeconds(30));
        Stopwatch since = Stopwatch.StartNew();
        Task feeding = FeedAsync(running.Input, WithoutTheTables(bytes, joined), bytesPerSecond, since, stopping.Token);

        TranscoderExit exit = await running.Completion.WaitAsync(stopping.Token);

        await stopping.CancelAsync();
        await Quietly(feeding);

        Assert.True(FfmpegComplaints.RefusedForWantOfAStream(exit.Note), exit.Note);
        Assert.Equal(captions is CaptionOutlet.Drawn, FfmpegComplaints.RefusedForWantOfACaptionStream(exit.Note));
    }

    private static byte[] WithTheTablesAtTheHead(byte[] broadcast, int from)
    {
        IReadOnlyList<(int Pid, bool Starts, int At)> packets = Packets(broadcast);
        (int Pid, bool Starts, int At) association = packets.First(packet => packet.Pid is PatPid && packet.Starts);
        IEnumerable<(int Pid, bool Starts, int At)> map = packets
            .SkipWhile(packet => packet.Pid is not SyntheticBroadcast.PmtPid || !packet.Starts)
            .Where(packet => packet.Pid is SyntheticBroadcast.PmtPid)
            .TakeWhile((packet, taken) => taken is 0 || !packet.Starts);

        return
        [
            .. map.Prepend(association).SelectMany(packet => broadcast.AsSpan(packet.At, PacketLength).ToArray()),
            .. broadcast.AsSpan(from).ToArray(),
        ];
    }

    private static byte[] WithoutTheTables(byte[] broadcast, int from)
        =>
        [
            .. Packets(broadcast)
                .Where(packet => packet.At >= from && packet.Pid is not (PatPid or SyntheticBroadcast.PmtPid))
                .SelectMany(packet => broadcast.AsSpan(packet.At, PacketLength).ToArray()),
        ];

    private static IReadOnlyList<(int Pid, bool Starts, int At)> Packets(byte[] broadcast)
        => [.. Enumerable.Range(0, broadcast.Length / PacketLength).Select(index => Header(broadcast, index * PacketLength))];

    private static (int Pid, bool Starts, int At) Header(byte[] broadcast, int at)
        => TransportPacket.TryRead(broadcast.AsSpan(at, PacketLength), out TransportPacket read)
            ? (read.Pid, read.PayloadUnitStart, at)
            : (Unreadable, false, at);

    private static SyntheticBroadcast Of(string broadcast)
        => broadcast switch
        {
            "measured" => SyntheticBroadcast.AsMeasured(),
            "standard definition" => SyntheticBroadcast.Of(SyntheticPicture.StandardDefinition),
            "full hd" => SyntheticBroadcast.Of(SyntheticPicture.FullHd),
            "dual mono" => SyntheticBroadcast.Sounding(SyntheticSound.DualMono),
            _ => throw new ArgumentOutOfRangeException(nameof(broadcast), broadcast, "A broadcast this test writes."),
        };

    private LiveTranscoderFactory Factory()
        => new(
            new LiveTranscodeSettings { Programme = Ffmpeg(), StopGrace = TimeSpan.FromSeconds(2) },
            budget,
            new SoftwareAlone(),
            new MachineSettings(),
            TimeProvider.System);

    private static string Ffmpeg()
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, FfmpegProgramme.Default))
            .FirstOrDefault(File.Exists) ?? FfmpegProgramme.Default;

    private static async Task FeedAsync(
        Stream into,
        ReadOnlyMemory<byte> broadcast,
        double bytesPerSecond,
        Stopwatch since,
        CancellationToken cancellationToken)
    {
        int sent = 0;

        while (sent < broadcast.Length && !cancellationToken.IsCancellationRequested)
        {
            int next = Math.Min(PacketLength * PacketsAtATime, broadcast.Length - sent);

            await into.WriteAsync(broadcast.Slice(sent, next), cancellationToken);
            await into.FlushAsync(cancellationToken);
            sent += next;

            TimeSpan due = TimeSpan.FromSeconds(sent / bytesPerSecond) - since.Elapsed;

            if (due > TimeSpan.Zero)
            {
                await Task.Delay(due, cancellationToken);
            }
        }
    }

    private static async Task<TimeSpan> FirstPictureAsync(Stream from, Stopwatch since, CancellationToken cancellationToken)
    {
        LiveFragmenter fragmenter = new(LiveTrack.Picture);
        byte[] mouthful = new byte[LiveFeed.Mouthful];
        int read;

        while ((read = await from.ReadAsync(mouthful, cancellationToken)) > 0)
        {
            LiveFragmenting made = fragmenter.Read(mouthful.AsSpan(0, read));

            Assert.Null(made.Fault);

            if (made.Fragments.Any(fragment => fragment.Kind is LiveFragmentKind.Media))
            {
                return since.Elapsed;
            }
        }

        throw new InvalidOperationException("the transcoder ended without writing a picture");
    }

    private static async Task<LivePts> FirstPictureStampAsync(Stream from, CancellationToken cancellationToken)
    {
        LiveFragmenter fragmenter = new(LiveTrack.Picture);
        LiveFrames frames = new();
        byte[] mouthful = new byte[LiveFeed.Mouthful];
        int read;

        while ((read = await from.ReadAsync(mouthful, cancellationToken)) > 0)
        {
            LiveFragmenting made = fragmenter.Read(mouthful.AsSpan(0, read));

            Assert.Null(made.Fault);

            if (made.Fragments.Select(frames.Of).FirstOrDefault(frame => frame.Channel is LiveChannel.Picture) is { } picture)
            {
                return picture.Pts;
            }
        }

        throw new InvalidOperationException("the transcoder ended without writing a picture");
    }

    private static (int Width, int Height) JpegSize(ReadOnlySpan<byte> jpeg)
    {
        int at = 2;

        while (at + 9 < jpeg.Length && jpeg[at] is 0xff)
        {
            byte marker = jpeg[at + 1];

            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                return (BinaryPrimitives.ReadUInt16BigEndian(jpeg[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(jpeg[(at + 5)..]));
            }

            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg[(at + 2)..]);
        }

        throw new InvalidOperationException("the still names no size");
    }

    private static async Task Quietly(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception gone) when (gone is OperationCanceledException or IOException or ObjectDisposedException)
        {
            return;
        }
    }

    private sealed class SoftwareAlone : ILiveEncoderSelector
    {
        public Task<LiveEncoderChoice> ChooseAsync(CancellationToken cancellationToken)
            => Task.FromResult(LiveEncoderChoice.Asked(LiveEncoder.Software));

        public Task<IReadOnlyList<VideoCodec>> FormatsAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<VideoCodec>>([VideoCodec.H264]);
    }
}

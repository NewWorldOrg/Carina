using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

using Carina.BroadcastTestSupport;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

using static Carina.Infrastructure.Tests.Unit.Infra.Streaming.LiveTranscoding;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[SupportedOSPlatform("linux")]
[Trait("Category", "Material")]
public sealed class HlsSegmenterMaterialTests : IDisposable
{
    private readonly string room = Directory.CreateTempSubdirectory("carina-segments").FullName;

    public void Dispose() => Directory.Delete(room, recursive: true);

    public static TheoryData<string> EveryProfile => LiveTranscoding.EveryProfile;

    [Theory(DisplayName = "BR-PD-022: what the live transcoder writes is cut into segments that each begin with a keyframe and last two seconds")]
    [MemberData(nameof(EveryProfile))]
    public async Task BrPd022WhatTheLiveTranscoderWritesIsCutIntoSegmentsOfTwoSeconds(string profile)
    {
        LiveProfile asked = LiveProfile.Find(profile)!;
        string written = await (SyntheticBroadcast.AsMeasured() with { Length = PastTheProbe })
            .WriteAsync(Path.Combine(room, "segmented.m2ts"));
        HlsSegmenter segmenter = new(new HlsSettings { SegmentsHeld = 100 });
        LiveFragmenter fragmenter = new(LiveTrack.Picture);
        LiveFrames frames = new();

        foreach (LiveFragment fragment in fragmenter.Read(await LiveAsync(written, asked)).Fragments)
        {
            segmenter.Take(frames.Of(fragment));
        }

        double keyframeFrames = Math.Round(asked.Rate.PerSecond * 2);
        TimeSpan everyTwoSeconds = TimeSpan.FromSeconds(keyframeFrames * asked.Rate.Denominator / asked.Rate.Numerator);
        IReadOnlyList<HlsSegment> cut = segmenter.Window.Segments;

        Assert.True(cut.Count >= 3, $"the transcoder's {PastTheProbe.TotalSeconds} s were cut into {cut.Count} segment(s)");
        Assert.All(
            cut,
            segment => Assert.True(
                (segment.Length - everyTwoSeconds).Duration() < TimeSpan.FromMilliseconds(1),
                string.Create(CultureInfo.InvariantCulture, $"segment {segment.Number} lasted {segment.Length.TotalSeconds:F4} s")));
        Assert.Equal(2, segmenter.Window.TargetSeconds);

        foreach (HlsSegment segment in cut)
        {
            string played = Path.Combine(room, string.Create(CultureInfo.InvariantCulture, $"segment-{segment.Number}.mp4"));

            await File.WriteAllBytesAsync(played, [.. segmenter.Initialisation!.Value.ToArray(), .. segmenter.Segment(segment.Number)!.Value.ToArray()]);

            IReadOnlyList<string> keyframes = await PictureKeyframesAsync(played);

            Assert.Equal((int)keyframeFrames, keyframes.Count);
            Assert.Equal("1", keyframes[0]);
            Assert.DoesNotContain("1", keyframes.Skip(1));
        }
    }

    [Fact(DisplayName = "BR-PD-022: a recording transcoded from a second into it is cut into an event's segments that each begin with a keyframe, its last seconds closed into the last of them")]
    public async Task BrPd022ARecordingTranscodedFromASecondIntoItIsCutIntoAnEventsSegments()
    {
        string written = await (SyntheticBroadcast.AsMeasured() with { Length = PastTheProbe })
            .WriteAsync(Path.Combine(room, "recorded.m2ts"));
        TimeSpan from = TimeSpan.FromSeconds(3);
        HlsSegmenter segmenter = new(new HlsSettings(), HlsPlaylistType.Event);
        LiveFragmenter fragmenter = new(LiveTrack.Picture);
        LiveFrames frames = new();

        foreach (LiveFragment fragment in fragmenter.Read(await PlayedAsync(written, from)).Fragments)
        {
            segmenter.Take(frames.Of(fragment));
        }

        Assert.False(fragmenter.Ended().Broke);

        segmenter.Finish();

        IReadOnlyList<HlsSegment> cut = segmenter.Window.Segments;
        TimeSpan whole = TimeSpan.FromTicks(cut.Sum(segment => segment.Length.Ticks));

        Assert.True(segmenter.Window.Ended);
        Assert.Equal(0, segmenter.Window.FirstNumber);
        Assert.True(cut.Count >= 4, $"the recording's {(PastTheProbe - from).TotalSeconds} s were cut into {cut.Count} segment(s)");
        Assert.True(
            (whole - (PastTheProbe - from)).Duration() < TimeSpan.FromSeconds(0.5),
            string.Create(CultureInfo.InvariantCulture, $"the segments lasted {whole.TotalSeconds:F3} s in all"));

        foreach (HlsSegment segment in cut)
        {
            string played = Path.Combine(room, string.Create(CultureInfo.InvariantCulture, $"recorded-{segment.Number}.mp4"));

            await File.WriteAllBytesAsync(played, [.. segmenter.Initialisation!.Value.ToArray(), .. segmenter.Segment(segment.Number)!.Value.ToArray()]);

            Assert.Equal("1", (await PictureKeyframesAsync(played))[0]);
        }
    }

    private static async Task<byte[]> PlayedAsync(string written, TimeSpan from)
    {
        ProcessStartInfo start = new(FfmpegProgramme.Default)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (string argument in (string[])
                 [
                     .. FfmpegPlaybackInvocation.Arguments(
                         Service,
                         LiveProfile.Hd30,
                         Interlaced,
                         LiveEncoder.Software,
                         Machine,
                         new StreamSource(written),
                         from,
                         SoundPlacement.WholeStream(0),
                         VideoCodec.H264),
                     .. FfmpegLiveInvocation.DeliveryFromTheStart(),
                 ])
        {
            start.ArgumentList.Add(argument);
        }

        using Process running = Process.Start(start)!;

        Task<string> complaint = running.StandardError.ReadToEndAsync();

        using MemoryStream delivered = new();

        await running.StandardOutput.BaseStream.CopyToAsync(delivered);
        await running.WaitForExitAsync();

        Assert.True(running.ExitCode is 0, await complaint);

        return delivered.ToArray();
    }

    private static async Task<IReadOnlyList<string>> PictureKeyframesAsync(string file)
    {
        var start = new ProcessStartInfo(Ffprobe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (string argument in (string[])["-v", "error", "-select_streams", "v:0", "-show_entries", "frame=key_frame", "-of", "default=nw=1:nk=1", file])
        {
            start.ArgumentList.Add(argument);
        }

        using Process probing = Process.Start(start)!;

        Task<string> complaint = probing.StandardError.ReadToEndAsync();
        string said = await probing.StandardOutput.ReadToEndAsync();

        await probing.WaitForExitAsync();

        Assert.True(probing.ExitCode is 0, await complaint);
        Assert.Empty(await complaint);

        return [.. said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}

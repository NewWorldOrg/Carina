using System.Security.Cryptography;
using System.Text;

using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class FfmpegQualityInvocationTests
{
    private static readonly DateTime Noon = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static readonly MachineSettings Machine = new() { Card = CardKind.Nvenc };

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    [Fact(DisplayName = "the samples are a minute each, five and ten minutes in, so a source has to reach eleven")]
    public void TheSamplesAreAMinuteEachFiveAndTenMinutesIn()
    {
        Assert.Equal([TimeSpan.FromSeconds(300), TimeSpan.FromSeconds(600)], FfmpegQualityInvocation.SampleStarts);
        Assert.Equal(TimeSpan.FromSeconds(60), FfmpegQualityInvocation.SampleLength);
        Assert.Equal(TimeSpan.FromMinutes(11), FfmpegQualityInvocation.ShortestSource);
        Assert.Equal(EncodeQualitySearch.Samples, FfmpegQualityInvocation.SampleStarts.Count);
    }

    [Fact(DisplayName = "a sample is cut without being encoded again, from the picture of the programme that was recorded and from no other, with no sound")]
    public void ASampleIsCutWithoutBeingEncodedAgain()
    {
        IReadOnlyList<string> cut = FfmpegQualityInvocation.Cut("/rec/a.ts", new ServiceId(1024), TimeSpan.FromSeconds(300), "/work/s");

        Assert.Equal(
            [
                "-nostdin", "-hide_banner", "-loglevel", "error", "-nostats", "-y",
                "-probesize", FfmpegEncodeInvocation.ProbeBytes, "-analyzeduration", FfmpegEncodeInvocation.ProbeMicroseconds,
                "-fflags", "discardcorrupt", "-ss", "300", "-t", "60", "-i", "/rec/a.ts",
                "-map", "p:1024:v:0", "-c", "copy", "-f", "mpegts", "/work/s",
            ],
            cut);
        Assert.Equal(FfmpegEncodeInvocation.VideoStream(new ServiceId(1024)), cut[cut.ToList().IndexOf("-map") + 1]);
    }

    [Fact(DisplayName = "the baseline is made by libx264 at medium and rate factor 20, through the same undoing of fields the case has, with no sound")]
    public void TheBaselineIsLibx264AtMediumAndTwenty()
    {
        EncodeProfile baseline = OnTheCard.Baseline.Encoding(EncodeRate.Unmeasured(), Noon);

        IReadOnlyList<string> arguments = FfmpegQualityInvocation.Trial("/work/s", baseline, EncodeEncoder.Software, Machine, 3, "/work/b");

        Assert.Equal(
            [
                "-nostdin", "-hide_banner", "-loglevel", "error", "-nostats", "-y",
                "-filter_threads", "3", "-threads", "3", "-i", "/work/s", "-map", "0:v:0",
                "-vf", "bwdif=mode=send_field",
                "-c:v", "libx264", "-preset", "medium", "-crf", "20",
                "-threads", "3", "-an", "-f", "mp4", "/work/b",
            ],
            arguments);
    }

    [Fact(DisplayName = "a trial is encoded the way a job of the same settings is: the same card, the same filters and the same encoder arguments, at the value tried")]
    public void ATrialIsEncodedTheWayAJobIs()
    {
        EncodeProfile tried = OnTheCard.Encoding(EncodeRate.Unmeasured().With(new ConstantQuantiser(24)), Noon);

        IReadOnlyList<string> arguments = FfmpegQualityInvocation.Trial("/work/s", tried, EncodeEncoder.Nvenc, Machine, 2, "/work/t");
        IReadOnlyList<string> job = FfmpegEncodeInvocation.Arguments(
            new ServiceId(1024),
            tried,
            EncodeEncoder.Nvenc,
            Machine,
            "/rec/a.ts",
            2,
            TimeSpan.Zero,
            EncodeSound.Of(Carina.Domain.Base.AudioMode.Undetermined, 1));

        Assert.Equal(Between(job, "-c:v", "-threads"), Between(arguments, "-c:v", "-threads"));
        Assert.Equal(Between(job, "-vf", "-c:v"), Between(arguments, "-vf", "-c:v"));
        Assert.Equal(Between(job, "-init_hw_device", "-threads"), Between(arguments, "-init_hw_device", "-threads"));
        Assert.Equal("24", arguments[arguments.ToList().IndexOf("-qp") + 1]);
        Assert.Equal("hevc_nvenc", arguments[arguments.ToList().IndexOf("-c:v") + 1]);
        Assert.Contains("-an", arguments);
    }

    [Fact(DisplayName = "a trial on a VAAPI card opens the render node the machine names")]
    public void ATrialOnVaapiOpensTheRenderNodeTheMachineNames()
    {
        var measured = new EncodeQualityCase("6.1", EncodeEncoder.Vaapi, EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame);
        var machine = new MachineSettings { RenderNode = "/dev/dri/renderD129" };

        IReadOnlyList<string> arguments = FfmpegQualityInvocation.Trial(
            "/work/s",
            measured.Encoding(EncodeRate.Unmeasured(), Noon),
            EncodeEncoder.Vaapi,
            machine,
            1,
            "/work/t");

        Assert.Equal("/dev/dri/renderD129", arguments[arguments.ToList().IndexOf("-vaapi_device") + 1]);
        Assert.Equal("h264_vaapi", arguments[arguments.ToList().IndexOf("-c:v") + 1]);
    }

    [Theory(DisplayName = "what was made is compared with the sample put through the same undoing of fields and the same size, the sample led by the frames asked, both numbered by their frame count on one time base")]
    [InlineData(Deinterlace.EveryField, EncodeResolution.AsSource, 1, "[1:v]bwdif=mode=send_field,trim=start_frame=1,settb=1/60,setpts=N[source];[0:v]settb=1/60,setpts=N[made];[made][source]psnr=shortest=1")]
    [InlineData(Deinterlace.EveryFrame, EncodeResolution.Hd, 0, "[1:v]bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,trim=start_frame=0,settb=1/60,setpts=N[source];[0:v]settb=1/60,setpts=N[made];[made][source]psnr=shortest=1")]
    [InlineData(Deinterlace.Leave, EncodeResolution.AsSource, 2, "[1:v]trim=start_frame=2,settb=1/60,setpts=N[source];[0:v]settb=1/60,setpts=N[made];[made][source]psnr=shortest=1")]
    public void WhatWasMadeIsComparedWithTheSampleShapedTheSameWay(Deinterlace deinterlace, EncodeResolution resolution, int lead, string graph)
    {
        var measured = new EncodeQualityCase("6.1", EncodeEncoder.Nvenc, EncodeCodec.H265, resolution, deinterlace);

        Assert.Equal(graph, FfmpegQualityInvocation.Graph(measured.Encoding(EncodeRate.Unmeasured(), Noon), lead));
    }

    [Theory(DisplayName = "the two sides of a comparison are paired frame by frame: each is stamped with its whole frame count on the same time base, never with a time worked out in fractions")]
    [InlineData(Deinterlace.EveryField)]
    [InlineData(Deinterlace.EveryFrame)]
    [InlineData(Deinterlace.Leave)]
    public void TheTwoSidesArePairedFrameByFrame(Deinterlace deinterlace)
    {
        var measured = new EncodeQualityCase("6.1", EncodeEncoder.Nvenc, EncodeCodec.H265, EncodeResolution.AsSource, deinterlace);

        string graph = FfmpegQualityInvocation.Graph(measured.Encoding(EncodeRate.Unmeasured(), Noon), 0);

        Assert.EndsWith(",settb=1/60,setpts=N[source];[0:v]settb=1/60,setpts=N[made];[made][source]psnr=shortest=1", graph, StringComparison.Ordinal);
        Assert.DoesNotContain("TB", graph, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a comparison never puts the sample on the card, reads what was made first and the sample second, and writes nothing")]
    public void AComparisonReadsWhatWasMadeFirstAndWritesNothing()
    {
        EncodeProfile tried = OnTheCard.Encoding(EncodeRate.Unmeasured(), Noon);

        IReadOnlyList<string> whole = FfmpegQualityInvocation.Compared("/work/t", "/work/s", tried, 1, 2, null);
        IReadOnlyList<string> head = FfmpegQualityInvocation.Compared("/work/t", "/work/s", tried, 1, 2, FfmpegQualityInvocation.FramesAnAlignmentLooksAt);

        Assert.Equal(
            [
                "-nostdin", "-hide_banner", "-loglevel", "info", "-nostats",
                "-filter_complex_threads", "2", "-threads", "2", "-i", "/work/t", "-threads", "2", "-i", "/work/s",
                "-lavfi", FfmpegQualityInvocation.Graph(tried, 1),
                "-f", "null", "-",
            ],
            whole);
        Assert.Equal(["-frames:v", "240", "-f", "null", "-"], head.Skip(head.Count - 5));
        Assert.DoesNotContain("hwupload", string.Join(' ', whole), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the version is asked of the programme itself")]
    public void TheVersionIsAskedOfTheProgramme()
        => Assert.Equal(["-hide_banner", "-version"], FfmpegQualityInvocation.Version());

    private static string[] Between(IReadOnlyList<string> arguments, string from, string until)
    {
        List<string> listed = [.. arguments];
        int start = listed.IndexOf(from);

        return [.. listed.Skip(start).TakeWhile((argument, index) => index is 0 || argument != until)];
    }

    [Fact(DisplayName = "the arguments a measurement encodes and compares with are the ones its revision was measured under: whoever changes them raises the revision, so every case is measured again, and writes the new mark beside the new number here")]
    public void TheArgumentsAreTheOnesTheRevisionWasMeasuredUnder()
    {
        Dictionary<int, string> marks = new() { [1] = "B6B04AB2871A7C56C09CC5011017057C314696C8C828DDBAF84AD0D2EEBAFA2C" };

        Assert.True(marks.ContainsKey(FfmpegQualityInvocation.Revision), "The revision in use has no mark written here.");
        Assert.Equal(marks[FfmpegQualityInvocation.Revision], MarkOfTheArguments());
        Assert.Equal(FfmpegQualityInvocation.Revision, marks.Keys.Max());
    }

    private static string MarkOfTheArguments()
    {
        var machine = new MachineSettings { Cores = 8, Card = CardKind.Vaapi };
        List<string> lines = [];

        foreach (EncodeEncoder encoder in Enum.GetValues<EncodeEncoder>())
        {
            lines.AddRange(LinesOf(encoder, machine));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    private static IEnumerable<string> LinesOf(EncodeEncoder encoder, MachineSettings machine)
        => from codec in Enum.GetValues<EncodeCodec>()
           from resolution in Enum.GetValues<EncodeResolution>()
           from deinterlace in Enum.GetValues<Deinterlace>()
           let profile = new EncodeQualityCase("6.1", encoder, codec, resolution, deinterlace).Encoding(EncodeRate.Unmeasured(), Noon)
           from arguments in new[]
           {
               FfmpegQualityInvocation.Trial("/work/s", profile, encoder, machine, 2, "/work/t"),
               FfmpegQualityInvocation.Compared("/work/t", "/work/s", profile, 0, 2, null),
               FfmpegQualityInvocation.Compared("/work/t", "/work/s", profile, 1, 2, FfmpegQualityInvocation.FramesAnAlignmentLooksAt),
           }
           select string.Join(' ', arguments);
}

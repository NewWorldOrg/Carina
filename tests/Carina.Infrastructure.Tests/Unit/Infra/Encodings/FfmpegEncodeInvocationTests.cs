using System.Globalization;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class FfmpegEncodeInvocationTests
{
    private const string Source = "/srv/recordings/0f8c.ts";

    private const string RenderNode = "/dev/dri/renderD129";

    private static readonly MachineSettings Machine = new() { RenderNode = RenderNode };

    private const string Destination = "/srv/encoded/0f8c.mp4";

    private const string Breaks = "/srv/encodes/0f8c.attempt1.chapters";

    private static readonly ServiceId Service = new(1040);

    private static readonly EncodeSound AsItStands = EncodeSound.EveryStreamAsItStands;

    private static readonly EncodeSound TwoLanguagesOnOneSound = EncodeSound.Of(AudioMode.DualMono, 1);

    private const int Cores = 2;

    private static readonly TimeSpan HeadSkip = TimeSpan.FromSeconds(0.5072);

    private static readonly DateTime At = new(2026, 9, 4, 3, 0, 0, DateTimeKind.Utc);

    public static TheoryData<EncodeCodec, EncodeResolution, Deinterlace, EncodeEncoder> EveryShapeOnEveryEncoder
    {
        get
        {
            var shapes = new TheoryData<EncodeCodec, EncodeResolution, Deinterlace, EncodeEncoder>();

            IEnumerable<(EncodeCodec Codec, EncodeResolution Resolution, Deinterlace Deinterlace, EncodeEncoder Encoder)> every =
                from codec in Enum.GetValues<EncodeCodec>()
                from resolution in Enum.GetValues<EncodeResolution>()
                from deinterlace in Enum.GetValues<Deinterlace>()
                from encoder in Enum.GetValues<EncodeEncoder>()
                select (codec, resolution, deinterlace, encoder);

            foreach ((EncodeCodec codec, EncodeResolution resolution, Deinterlace deinterlace, EncodeEncoder encoder) in every)
            {
                shapes.Add(codec, resolution, deinterlace, encoder);
            }

            return shapes;
        }
    }

    public static TheoryData<EncodeCodec, EncodeResolution, Deinterlace, EncodeEncoder, string, string> EveryShapeOnEveryEncoderWrittenOut
        => new()
        {
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.Leave, EncodeEncoder.Software, "", "libx264" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryFrame, EncodeEncoder.Software, "bwdif=mode=send_frame", "libx264" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryField, EncodeEncoder.Software, "bwdif=mode=send_field", "libx264" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.Leave, EncodeEncoder.Software, "scale=1920:1080:flags=bicubic,setsar=1", "libx264" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.EveryFrame, EncodeEncoder.Software, "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1", "libx264" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.EveryField, EncodeEncoder.Software, "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1", "libx264" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.Leave, EncodeEncoder.Software, "scale=1280:720:flags=bicubic,setsar=1", "libx264" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, EncodeEncoder.Software, "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1", "libx264" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryField, EncodeEncoder.Software, "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1", "libx264" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.Leave, EncodeEncoder.Software, "", "libx265" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryFrame, EncodeEncoder.Software, "bwdif=mode=send_frame", "libx265" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, EncodeEncoder.Software, "bwdif=mode=send_field", "libx265" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.Leave, EncodeEncoder.Software, "scale=1920:1080:flags=bicubic,setsar=1", "libx265" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.EveryFrame, EncodeEncoder.Software, "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1", "libx265" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.EveryField, EncodeEncoder.Software, "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1", "libx265" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.Leave, EncodeEncoder.Software, "scale=1280:720:flags=bicubic,setsar=1", "libx265" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryFrame, EncodeEncoder.Software, "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1", "libx265" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryField, EncodeEncoder.Software, "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1", "libx265" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.Leave, EncodeEncoder.Vaapi, "format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryFrame, EncodeEncoder.Vaapi, "bwdif=mode=send_frame,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryField, EncodeEncoder.Vaapi, "bwdif=mode=send_field,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.Leave, EncodeEncoder.Vaapi, "scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.EveryFrame, EncodeEncoder.Vaapi, "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.EveryField, EncodeEncoder.Vaapi, "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.Leave, EncodeEncoder.Vaapi, "scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, EncodeEncoder.Vaapi, "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryField, EncodeEncoder.Vaapi, "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_vaapi" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.Leave, EncodeEncoder.Vaapi, "format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryFrame, EncodeEncoder.Vaapi, "bwdif=mode=send_frame,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, EncodeEncoder.Vaapi, "bwdif=mode=send_field,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.Leave, EncodeEncoder.Vaapi, "scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.EveryFrame, EncodeEncoder.Vaapi, "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.EveryField, EncodeEncoder.Vaapi, "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.Leave, EncodeEncoder.Vaapi, "scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryFrame, EncodeEncoder.Vaapi, "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryField, EncodeEncoder.Vaapi, "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_vaapi" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.Leave, EncodeEncoder.Nvenc, "format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryFrame, EncodeEncoder.Nvenc, "bwdif=mode=send_frame,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.AsSource, Deinterlace.EveryField, EncodeEncoder.Nvenc, "bwdif=mode=send_field,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.Leave, EncodeEncoder.Nvenc, "scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.EveryFrame, EncodeEncoder.Nvenc, "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.FullHd, Deinterlace.EveryField, EncodeEncoder.Nvenc, "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.Leave, EncodeEncoder.Nvenc, "scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryFrame, EncodeEncoder.Nvenc, "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.EveryField, EncodeEncoder.Nvenc, "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "h264_nvenc" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.Leave, EncodeEncoder.Nvenc, "format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryFrame, EncodeEncoder.Nvenc, "bwdif=mode=send_frame,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.AsSource, Deinterlace.EveryField, EncodeEncoder.Nvenc, "bwdif=mode=send_field,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.Leave, EncodeEncoder.Nvenc, "scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.EveryFrame, EncodeEncoder.Nvenc, "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.FullHd, Deinterlace.EveryField, EncodeEncoder.Nvenc, "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.Leave, EncodeEncoder.Nvenc, "scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryFrame, EncodeEncoder.Nvenc, "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_nvenc" },
            { EncodeCodec.H265, EncodeResolution.Hd, Deinterlace.EveryField, EncodeEncoder.Nvenc, "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload", "hevc_nvenc" },
        };

    private static EncodeProfile Profile(
        EncodeCodec codec = EncodeCodec.H264,
        EncodeResolution resolution = EncodeResolution.AsSource,
        Deinterlace deinterlace = Deinterlace.EveryFrame,
        string label = "Standard",
        int rateFactor = 22,
        int quantiser = 24)
        => EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel(label),
            codec,
            resolution,
            deinterlace,
            new ConstantRateFactor(rateFactor),
            new ConstantQuantiser(quantiser),
            At);

    [Fact(DisplayName = "BR-ED2-006: a run leaves the packets that arrived broken out of its source only when it is asked to")]
    public void ARunLeavesOutWhatArrivedBrokenOnlyWhenAsked()
    {
        string[] entire = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands)];
        string[] whole = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands, onlyWhatArrivedWhole: true)];
        int at = whole.IndexOf("-fflags");

        Assert.DoesNotContain("-fflags", entire);
        Assert.True(whole.AsSpan(at, 4).SequenceEqual(["-fflags", "discardcorrupt", "-i", Source]));
        Assert.Equal(string.Join(' ', entire), string.Join(' ', whole).Replace("-fflags discardcorrupt ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void TheWrittenOutArgumentsHoldOneRowForEveryShapeOnEveryEncoder()
    {
        (EncodeCodec, EncodeResolution, Deinterlace, EncodeEncoder)[] written =
        [
            .. EveryShapeOnEveryEncoderWrittenOut.Select(row => ((EncodeCodec)row[0], (EncodeResolution)row[1], (Deinterlace)row[2], (EncodeEncoder)row[3])),
        ];
        (EncodeCodec, EncodeResolution, Deinterlace, EncodeEncoder)[] every =
        [
            .. EveryShapeOnEveryEncoder.Select(row => ((EncodeCodec)row[0], (EncodeResolution)row[1], (Deinterlace)row[2], (EncodeEncoder)row[3])),
        ];

        Assert.Equal(every.Order(), written.Order());
    }

    [Theory]
    [MemberData(nameof(EveryShapeOnEveryEncoderWrittenOut))]
    public void EveryShapeOnEitherEncoderAsksForExactlyTheseArguments(
        EncodeCodec codec,
        EncodeResolution resolution,
        Deinterlace deinterlace,
        EncodeEncoder encoder,
        string filter,
        string video)
    {
        string[] onTheCard = encoder switch
        {
            EncodeEncoder.Vaapi => ["-vaapi_device", RenderNode],
            EncodeEncoder.Nvenc => ["-init_hw_device", "cuda=cu", "-filter_hw_device", "cu"],
            _ => [],
        };
        string[] rateControl = encoder switch
        {
            EncodeEncoder.Vaapi => ["-rc_mode", "CQP", "-qp", "24"],
            EncodeEncoder.Nvenc => ["-rc", "constqp", "-qp", "24"],
            _ => ["-preset", "medium", "-crf", "22"],
        };
        string[] looking = filter.Length is 0 ? [] : ["-vf", filter];
        string[] tagged = codec is EncodeCodec.H265 ? ["-tag:v", "hvc1"] : [];
        string[] expected =
        [
            "-nostdin",
            "-hide_banner",
            "-loglevel",
            "error",
            "-nostats",
            "-progress",
            "pipe:1",
            "-y",
            "-filter_threads",
            "2",
            .. onTheCard,
            "-threads",
            "2",
            "-probesize",
            "20000000",
            "-analyzeduration",
            "10000000",
            "-i",
            Source,
            "-ss",
            "0.5072",
            "-map",
            "p:1040:v:0",
            "-map",
            "p:1040:a",
            .. looking,
            "-c:v",
            video,
            .. rateControl,
            .. tagged,
            "-threads",
            "2",
            "-c:a",
            "copy",
            "-bsf:a",
            "aac_adtstoasc",
            "-f",
            "mp4",
            "-movflags",
            "faststart",
            Destination,
        ];
        string[] asked =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(codec, resolution, deinterlace), encoder, Machine, Source, Cores, HeadSkip, AsItStands),
            .. FfmpegEncodeInvocation.Delivery(Destination),
        ];

        Assert.Equal(expected, asked);
    }

    [Theory]
    [InlineData(ConstantRateFactor.Finest, ConstantQuantiser.Finest, "0", "0")]
    [InlineData(ConstantRateFactor.Coarsest, ConstantQuantiser.Coarsest, "51", "51")]
    public void TheRateControlAtEitherEndOfItsRangeIsWrittenAsItsDigitsAlone(int rateFactor, int quantiser, string onTheProcessor, string onTheCard)
    {
        IReadOnlyList<string> software = FfmpegEncodeInvocation.Arguments(
            Service, Profile(rateFactor: rateFactor, quantiser: quantiser), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands);
        IReadOnlyList<string> vaapi = FfmpegEncodeInvocation.Arguments(
            Service, Profile(rateFactor: rateFactor, quantiser: quantiser), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands);
        IReadOnlyList<string> nvenc = FfmpegEncodeInvocation.Arguments(
            Service, Profile(rateFactor: rateFactor, quantiser: quantiser), EncodeEncoder.Nvenc, Machine, Source, Cores, HeadSkip, AsItStands);

        Assert.Equal(onTheProcessor, software[software.ToList().IndexOf("-crf") + 1]);
        Assert.Equal(onTheCard, vaapi[vaapi.ToList().IndexOf("-qp") + 1]);
        Assert.Equal(onTheCard, nvenc[nvenc.ToList().IndexOf("-qp") + 1]);
    }

    [Theory]
    [MemberData(nameof(TextAShellWouldReadAgain.Every), MemberType = typeof(TextAShellWouldReadAgain))]
    public void APathCarryingTextAShellWouldReadAgainIsHandedOverAsOneArgumentInItsOwnPlace(string slipped)
    {
        string source = "/srv/recordings/" + slipped + ".ts";
        string breaks = "/srv/encodes/" + slipped + ".chapters";
        string destination = "/srv/encodes/" + slipped + ".encoding";

        string[] plain =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound, Breaks),
            .. FfmpegEncodeInvocation.Delivery(Destination),
        ];
        string[] carrying =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, source, Cores, HeadSkip, TwoLanguagesOnOneSound, breaks),
            .. FfmpegEncodeInvocation.Delivery(destination),
        ];
        string[] expected =
        [
            .. plain.Select(argument => argument switch
            {
                Source => source,
                Breaks => breaks,
                Destination => destination,
                _ => argument,
            }),
        ];

        Assert.Equal(expected, carrying);

        string[] headPlain = [.. FfprobeHeadInvocation.Arguments(Source, Service)];
        string[] headCarrying = [.. FfprobeHeadInvocation.Arguments(source, Service)];
        string[] lengthPlain = [.. FfprobeLengthInvocation.Arguments(Source)];
        string[] lengthCarrying = [.. FfprobeLengthInvocation.Arguments(source)];

        Assert.Equal([.. headPlain.Select(argument => argument == Source ? source : argument)], headCarrying);
        Assert.Equal([.. lengthPlain.Select(argument => argument == Source ? source : argument)], lengthCarrying);
    }

    [Theory]
    [InlineData("; rm -rf /")]
    [InlineData("`whoami`")]
    [InlineData("$(whoami)")]
    public void AProfileLabelledWithTextAShellWouldReadAgainAsksForTheArgumentsAPlainOneDoes(string label)
    {
        foreach (object[] shape in EveryShapeOnEveryEncoder)
        {
            var codec = (EncodeCodec)shape[0];
            var resolution = (EncodeResolution)shape[1];
            var deinterlace = (Deinterlace)shape[2];
            var encoder = (EncodeEncoder)shape[3];

            IReadOnlyList<string> labelled = FfmpegEncodeInvocation.Arguments(
                Service, Profile(codec, resolution, deinterlace, label), encoder, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound, Breaks);

            Assert.Equal(
                FfmpegEncodeInvocation.Arguments(Service, Profile(codec, resolution, deinterlace), encoder, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound, Breaks),
                labelled);
            Assert.DoesNotContain(labelled, argument => argument.Contains(label, StringComparison.Ordinal));
        }
    }

    [Fact(DisplayName = "a broadcast that put two languages on one sound is encoded with the main language in both ears, not with both languages side by side")]
    public void TheArgumentsForTwoLanguagesOnOneSoundAreExactlyThese()
        => Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-y",
                "-filter_threads",
                "2",
                "-threads",
                "2",
                "-probesize",
                "20000000",
                "-analyzeduration",
                "10000000",
                "-i",
                Source,
                "-ss",
                "0.5072",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a:0",
                "-vf",
                "bwdif=mode=send_frame",
                "-c:v",
                "libx264",
                "-preset",
                "medium",
                "-crf",
                "22",
                "-threads",
                "2",
                "-af",
                "pan=stereo|c0=c0|c1=c0",
                "-c:a",
                "aac",
                "-b:a",
                "192k",
            ],
            FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(),
                EncodeEncoder.Software,
                Machine,
                Source,
                Cores,
                HeadSkip,
                TwoLanguagesOnOneSound));

    [Fact(DisplayName = "the card puts the main language in both ears exactly as the processor does, because the real machine encodes on the card")]
    public void TheArgumentsForTwoLanguagesOnOneSoundOnTheCardAreExactlyThese()
        => Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-y",
                "-filter_threads",
                "2",
                "-vaapi_device",
                RenderNode,
                "-threads",
                "2",
                "-probesize",
                "20000000",
                "-analyzeduration",
                "10000000",
                "-i",
                Source,
                "-ss",
                "0.5072",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a:0",
                "-vf",
                "bwdif=mode=send_frame,format=nv12,hwupload",
                "-c:v",
                "h264_vaapi",
                "-rc_mode",
                "CQP",
                "-qp",
                "24",
                "-threads",
                "2",
                "-af",
                "pan=stereo|c0=c0|c1=c0",
                "-c:a",
                "aac",
                "-b:a",
                "192k",
            ],
            FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(),
                EncodeEncoder.Vaapi,
                Machine,
                Source,
                Cores,
                HeadSkip,
                TwoLanguagesOnOneSound));

    [Fact(DisplayName = "the chapters are read from an input of their own and baked into the output, and the arguments are exactly these")]
    public void TheArgumentsWithChaptersToBakeInAreExactlyThese()
        => Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-y",
                "-filter_threads",
                "2",
                "-threads",
                "2",
                "-probesize",
                "20000000",
                "-analyzeduration",
                "10000000",
                "-i",
                Source,
                "-f",
                "ffmetadata",
                "-i",
                Breaks,
                "-ss",
                "0.5072",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a",
                "-map_chapters",
                "1",
                "-vf",
                "bwdif=mode=send_frame",
                "-c:v",
                "libx264",
                "-preset",
                "medium",
                "-crf",
                "22",
                "-threads",
                "2",
                "-c:a",
                "copy",
                "-bsf:a",
                "aac_adtstoasc",
            ],
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands, Breaks));

    [Fact(DisplayName = "the card bakes the chapters in exactly as the processor does, because the real machine encodes on the card")]
    public void TheCardsArgumentsWithChaptersToBakeInAreExactlyThese()
        => Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-y",
                "-filter_threads",
                "2",
                "-vaapi_device",
                RenderNode,
                "-threads",
                "2",
                "-probesize",
                "20000000",
                "-analyzeduration",
                "10000000",
                "-i",
                Source,
                "-f",
                "ffmetadata",
                "-i",
                Breaks,
                "-ss",
                "0.5072",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a",
                "-map_chapters",
                "1",
                "-vf",
                "bwdif=mode=send_frame,format=nv12,hwupload",
                "-c:v",
                "h264_vaapi",
                "-rc_mode",
                "CQP",
                "-qp",
                "24",
                "-threads",
                "2",
                "-c:a",
                "copy",
                "-bsf:a",
                "aac_adtstoasc",
            ],
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands, Breaks));

    [Theory(DisplayName = "a run with nothing to bake in is the run it was before, argument for argument, on either encoder")]
    [InlineData(EncodeEncoder.Software)]
    [InlineData(EncodeEncoder.Vaapi)]
    public void ARunWithNothingToBakeInIsTheRunItWasBefore(EncodeEncoder encoder)
    {
        IReadOnlyList<string> withoutSaying =
            FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, Machine, Source, Cores, HeadSkip, AsItStands);

        Assert.Equal(withoutSaying, FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, Machine, Source, Cores, HeadSkip, AsItStands, null));
        Assert.Equal(withoutSaying, FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, Machine, Source, Cores, HeadSkip, AsItStands, string.Empty));
        Assert.Equal(
            FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound),
            FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound, null));
        Assert.Equal(1, withoutSaying.Count(argument => argument == "-i"));
        Assert.DoesNotContain("-map_chapters", withoutSaying);
        Assert.DoesNotContain("ffmetadata", withoutSaying);
    }

    [Fact(DisplayName = "the chapters stand after the recording among the inputs, because a stream asked for by its programme with no file number in front of it names the first input")]
    public void TheChaptersStandAfterTheRecordingAmongTheInputs()
    {
        string[] arguments =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands, Breaks),
        ];

        int recording = Array.IndexOf(arguments, Source);
        int breaks = Array.IndexOf(arguments, Breaks);
        int mapped = Array.IndexOf(arguments, "-map_chapters");

        Assert.Equal(2, arguments.Count(argument => argument == "-i"));
        Assert.Equal(Source, arguments[Array.IndexOf(arguments, "-i") + 1]);
        Assert.True(recording < breaks, "the recording is the first input and the chapters the second");
        Assert.Equal("ffmetadata", arguments[Array.IndexOf(arguments, "-f") + 1]);
        Assert.True(Array.IndexOf(arguments, "-f") < breaks, "the chapters are declared to be metadata before they are opened");
        Assert.True(breaks < Array.IndexOf(arguments, "-ss"), "the skip stays an output option, after every input");
        Assert.True(mapped > Array.IndexOf(arguments, "-map"), "the chapters are taken from the input the streams are not");
        Assert.Equal(FfmpegEncodeInvocation.ChaptersInput, arguments[mapped + 1]);
        Assert.All(
            arguments.Select((argument, at) => (argument, at)).Where(pair => pair.at > 0 && arguments[pair.at - 1] == "-map"),
            pair => Assert.StartsWith("p:", pair.argument, StringComparison.Ordinal));
    }

    [Fact]
    public void TheArgumentsForOneSoundAndTheChaptersToBakeInAreBothTakenTogether()
    {
        string[] arguments =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound, Breaks),
        ];

        Assert.Contains("p:1040:a:0", arguments);
        Assert.Contains("pan=stereo|c0=c0|c1=c0", arguments);
        Assert.Contains("-map_chapters", arguments);
    }

    [Fact]
    public void TheMainLanguageIsTakenFromTheSameChannelPlaybackTakesItFrom()
        => Assert.Contains(
            FfmpegPlaybackInvocation.TheLeftChannelInBothEars,
            FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(),
                EncodeEncoder.Software,
                Machine,
                Source,
                Cores,
                HeadSkip,
                TwoLanguagesOnOneSound));

    [Fact(DisplayName = "two languages on the main sound beside a second stream are baked from the main sound alone, its main language in both ears")]
    public void TwoLanguagesOnTheMainSoundBesideASecondStreamAreBakedFromTheMainSoundAlone()
    {
        string[] arguments =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, EncodeSound.Of(AudioMode.DualMono, 2)),
        ];

        Assert.Contains("p:1040:a:0", arguments);
        Assert.DoesNotContain("p:1040:a", arguments);
        Assert.Contains(FfmpegPlaybackInvocation.TheLeftChannelInBothEars, arguments);
    }

    [Theory(DisplayName = "a sound that stands on a stream of its own is copied over exactly as it was before any language was chosen")]
    [InlineData(AudioMode.Undetermined, ProgrammeSnapshot.SoundsUnannounced)]
    [InlineData(AudioMode.Mono, 1)]
    [InlineData(AudioMode.Stereo, 1)]
    [InlineData(AudioMode.Surround, 1)]
    [InlineData(AudioMode.Stereo, 2)]
    public void ASoundOnAStreamOfItsOwnIsCopiedOverExactlyAsItWas(AudioMode audio, int sounds)
        => Assert.Equal(
            FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(),
                EncodeEncoder.Software,
                Machine,
                Source,
                Cores,
                HeadSkip,
                AsItStands),
            FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(),
                EncodeEncoder.Software,
                Machine,
                Source,
                Cores,
                HeadSkip,
                EncodeSound.Of(audio, sounds)));

    [Fact]
    public void ARunIsBuiltForOneSoundOrForNone()
        => Assert.Throws<ArgumentNullException>(() => FfmpegEncodeInvocation.Arguments(
            Service,
            Profile(),
            EncodeEncoder.Software,
            Machine,
            Source,
            Cores,
            HeadSkip,
            null!));

    [Fact]
    public void TheSoftwareArgumentsAreExactlyThese()
        => Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-y",
                "-filter_threads",
                "2",
                "-threads",
                "2",
                "-probesize",
                "20000000",
                "-analyzeduration",
                "10000000",
                "-i",
                Source,
                "-ss",
                "0.5072",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a",
                "-vf",
                "bwdif=mode=send_frame",
                "-c:v",
                "libx264",
                "-preset",
                "medium",
                "-crf",
                "22",
                "-threads",
                "2",
                "-c:a",
                "copy",
                "-bsf:a",
                "aac_adtstoasc",
            ],
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands));

    [Fact]
    public void TheCardsArgumentsAreExactlyThese()
        => Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-nostats",
                "-progress",
                "pipe:1",
                "-y",
                "-filter_threads",
                "2",
                "-vaapi_device",
                RenderNode,
                "-threads",
                "2",
                "-probesize",
                "20000000",
                "-analyzeduration",
                "10000000",
                "-i",
                Source,
                "-ss",
                "0.5072",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a",
                "-vf",
                "bwdif=mode=send_frame,format=nv12,hwupload",
                "-c:v",
                "h264_vaapi",
                "-rc_mode",
                "CQP",
                "-qp",
                "24",
                "-threads",
                "2",
                "-c:a",
                "copy",
                "-bsf:a",
                "aac_adtstoasc",
            ],
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands));

    [Fact(DisplayName = "the card is only ever given a quantiser, and the processor only a rate factor")]
    public void TheCardIsOnlyEverGivenAQuantiserAndTheProcessorOnlyARateFactor()
    {
        IReadOnlyList<string> onTheCard =
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands);
        IReadOnlyList<string> onTheProcessor =
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands);

        Assert.Contains("-rc_mode", onTheCard);
        Assert.Contains("CQP", onTheCard);
        Assert.Contains("-qp", onTheCard);
        Assert.DoesNotContain("-b:v", onTheCard);
        Assert.DoesNotContain("-maxrate", onTheCard);
        Assert.DoesNotContain("-bufsize", onTheCard);
        Assert.DoesNotContain("-crf", onTheCard);

        Assert.Contains("-crf", onTheProcessor);
        Assert.DoesNotContain("-qp", onTheProcessor);
        Assert.DoesNotContain("-b:v", onTheProcessor);
    }

    [Fact(DisplayName = "an NVIDIA card is opened as the CUDA device before the input, handed the frames by hwupload on that device, and given the same quantiser at constant QP")]
    public void AnNvidiaCardIsOpenedAsTheCudaDeviceAndGivenTheSameQuantiser()
    {
        string[] onTheCard = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H265), EncodeEncoder.Nvenc, Machine, Source, Cores, HeadSkip, AsItStands)];

        Assert.Equal("cuda=cu", onTheCard[Array.IndexOf(onTheCard, "-init_hw_device") + 1]);
        Assert.Equal("cu", onTheCard[Array.IndexOf(onTheCard, "-filter_hw_device") + 1]);
        Assert.True(Array.IndexOf(onTheCard, "-init_hw_device") < Array.IndexOf(onTheCard, "-i"));
        Assert.EndsWith("format=nv12,hwupload", onTheCard[Array.IndexOf(onTheCard, "-vf") + 1], StringComparison.Ordinal);
        Assert.Equal("hevc_nvenc", onTheCard[Array.IndexOf(onTheCard, "-c:v") + 1]);
        Assert.Equal("constqp", onTheCard[Array.IndexOf(onTheCard, "-rc") + 1]);
        Assert.Equal("24", onTheCard[Array.IndexOf(onTheCard, "-qp") + 1]);
        Assert.Equal("hvc1", onTheCard[Array.IndexOf(onTheCard, "-tag:v") + 1]);
        Assert.DoesNotContain("-vaapi_device", onTheCard);
        Assert.DoesNotContain("-rc_mode", onTheCard);
        Assert.DoesNotContain("-hwaccel", onTheCard);
        Assert.DoesNotContain("-crf", onTheCard);
        Assert.DoesNotContain(onTheCard, argument => argument.Contains("/dev/", StringComparison.Ordinal));
        Assert.DoesNotContain(onTheCard, argument => argument.Contains("cuvid", StringComparison.Ordinal) || argument.Contains("_cuda", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a run handed a coarser rate writes it where the profile's would be, and changes nothing else")]
    public void ARunHandedACoarserRateWritesItWhereTheProfilesWouldBe()
    {
        EncodeProfile profile = Profile();
        EncodeRate coarser = EncodeRate.Of(profile).Coarser();

        foreach (EncodeEncoder encoder in Enum.GetValues<EncodeEncoder>())
        {
            string[] asDefined = [.. FfmpegEncodeInvocation.Arguments(Service, profile, encoder, Machine, Source, Cores, HeadSkip, AsItStands, Breaks)];
            string[] again = [.. FfmpegEncodeInvocation.Arguments(Service, profile, encoder, Machine, Source, Cores, HeadSkip, AsItStands, Breaks, coarser)];
            string flag = encoder is EncodeEncoder.Software ? "-crf" : "-qp";
            int at = Array.IndexOf(asDefined, flag) + 1;

            Assert.Equal(EncodeRate.Of(profile).On(encoder).ToString(CultureInfo.InvariantCulture), asDefined[at]);
            Assert.Equal(coarser.On(encoder).ToString(CultureInfo.InvariantCulture), again[at]);
            Assert.Equal(asDefined.Where((_, index) => index != at), again.Where((_, index) => index != at));
            Assert.Equal(asDefined, FfmpegEncodeInvocation.Arguments(Service, profile, encoder, Machine, Source, Cores, HeadSkip, AsItStands, Breaks, EncodeRate.Of(profile)));
        }
    }

    [Theory(DisplayName = "nothing that reaches an argument was written by anyone but this repository")]
    [MemberData(nameof(EveryShapeOnEveryEncoder))]
    public void EveryArgumentIsAnOptionNameAConstantOrThePathItWasHandedIn(
        EncodeCodec codec,
        EncodeResolution resolution,
        Deinterlace deinterlace,
        EncodeEncoder encoder)
    {
        string[] known =
        [
            "-nostdin",
            "-hide_banner",
            "-loglevel",
            "error",
            "-nostats",
            "-progress",
            "pipe:1",
            "-y",
            "-filter_threads",
            "-threads",
            "2",
            "-vaapi_device",
            RenderNode,
            "-init_hw_device",
            "cuda=cu",
            "-filter_hw_device",
            "cu",
            "-probesize",
            "20000000",
            "-analyzeduration",
            "10000000",
            "-i",
            Source,
            "-f",
            "ffmetadata",
            Breaks,
            "-map_chapters",
            "1",
            "-ss",
            "0.5072",
            "-map",
            "p:1040:v:0",
            "p:1040:a",
            "p:1040:a:0",
            "-vf",
            "-c:v",
            "libx264",
            "libx265",
            "h264_vaapi",
            "hevc_vaapi",
            "h264_nvenc",
            "hevc_nvenc",
            "-preset",
            "medium",
            "-crf",
            "22",
            "-rc_mode",
            "CQP",
            "-rc",
            "constqp",
            "-qp",
            "24",
            "-tag:v",
            "hvc1",
            "-c:a",
            "copy",
            "-bsf:a",
            "aac_adtstoasc",
            "-af",
            FfmpegPlaybackInvocation.TheLeftChannelInBothEars,
            "aac",
            "-b:a",
            "192k",
            "bwdif=mode=send_frame",
            "bwdif=mode=send_field",
            "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1",
            "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1",
            "scale=1920:1080:flags=bicubic,setsar=1",
            "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1",
            "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1",
            "scale=1280:720:flags=bicubic,setsar=1",
            "bwdif=mode=send_frame,format=nv12,hwupload",
            "bwdif=mode=send_field,format=nv12,hwupload",
            "format=nv12,hwupload",
            "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload",
            "scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
            "scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_frame,format=nv12,hwupload",
            "bwdif=mode=send_field,format=nv12,hwupload",
            "format=nv12,hwupload",
            "bwdif=mode=send_frame,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_field,scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload",
            "scale=1920:1080:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
            "bwdif=mode=send_field,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
            "scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
        ];

        IReadOnlyList<string> arguments =
        [
            .. FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(codec, resolution, deinterlace),
                encoder,
                Machine,
                Source,
                Cores,
                HeadSkip,
                AsItStands),
            .. FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(codec, resolution, deinterlace),
                encoder,
                Machine,
                Source,
                Cores,
                HeadSkip,
                TwoLanguagesOnOneSound,
                Breaks),
        ];

        Assert.All(arguments, argument => Assert.Contains(argument, known, StringComparer.Ordinal));
    }

    [Theory(DisplayName = "an argument is never one piece of text carrying another")]
    [MemberData(nameof(EveryShapeOnEveryEncoder))]
    public void AnArgumentIsNeverOnePieceOfTextCarryingAnother(
        EncodeCodec codec,
        EncodeResolution resolution,
        Deinterlace deinterlace,
        EncodeEncoder encoder)
    {
        IReadOnlyList<string> arguments =
        [
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(codec, resolution, deinterlace), encoder, Machine, Source, Cores, HeadSkip, AsItStands),
            .. FfmpegEncodeInvocation.Arguments(Service, Profile(codec, resolution, deinterlace), encoder, Machine, Source, Cores, HeadSkip, TwoLanguagesOnOneSound, Breaks),
            .. FfmpegEncodeInvocation.Delivery(Destination),
        ];

        string[] whatAShellWouldReadAgain = [" ", ";", "|", "&", "`", "$(", "\n"];
        string[] writtenHereAndReadByNoShell =
        [
            Source,
            Destination,
            Breaks,
            FfmpegPlaybackInvocation.TheLeftChannelInBothEars,
        ];

        Assert.All(
            arguments.Where(argument => !writtenHereAndReadByNoShell.Contains(argument, StringComparer.Ordinal)),
            argument => Assert.DoesNotContain(
                whatAShellWouldReadAgain,
                mark => argument.Contains(mark, StringComparison.Ordinal)));
    }

    [Fact]
    public void TheCardIsOnlyReachedForWhenItIsTheCardThatIsAsked()
    {
        Assert.DoesNotContain(
            "-vaapi_device",
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands));

        Assert.Contains(
            "-vaapi_device",
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.DoesNotContain(
            "-init_hw_device",
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.DoesNotContain(
            "-init_hw_device",
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands));
    }

    [Fact]
    public void AnInterlacedProfileSaysHowItIsUndoneAndOneLeftAloneSaysNothing()
    {
        Assert.Equal("bwdif=mode=send_field", FilterIn(Profile(deinterlace: Deinterlace.EveryField), EncodeEncoder.Software));
        Assert.DoesNotContain(
            "-vf",
            FfmpegEncodeInvocation.Arguments(Service, Profile(deinterlace: Deinterlace.Leave), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands));
    }

    [Fact]
    public void AProfileThatKeepsTheSourcesSizeAsksForNoScaling()
        => Assert.DoesNotContain(
            "scale",
            FilterIn(Profile(resolution: EncodeResolution.AsSource), EncodeEncoder.Software),
            StringComparison.Ordinal);

    [Theory(DisplayName = "the samples are squared up only where the picture has just been resized, because a broadcast sends 1440 by 1080 with samples 4:3 wide and squaring those without resizing turns a 16:9 picture into a 4:3 one")]
    [InlineData(EncodeResolution.AsSource, false)]
    [InlineData(EncodeResolution.FullHd, true)]
    [InlineData(EncodeResolution.Hd, true)]
    public void TheSamplesAreSquaredUpOnlyWhereThePictureIsResized(EncodeResolution resolution, bool squaredUp)
    {
        foreach (EncodeEncoder encoder in Enum.GetValues<EncodeEncoder>())
        {
            foreach (Deinterlace deinterlace in Enum.GetValues<Deinterlace>())
            {
                string[] arguments =
                [
                    .. FfmpegEncodeInvocation.Arguments(
                        Service,
                        Profile(resolution: resolution, deinterlace: deinterlace),
                        encoder,
                        Machine,
                        Source,
                        Cores,
                        HeadSkip,
                        AsItStands),
                ];

                Assert.Equal(
                    squaredUp,
                    arguments.Any(argument => argument.Contains("setsar", StringComparison.Ordinal)));
            }
        }
    }

    [Fact(DisplayName = "a run with nothing to do to the picture asks for no -vf at all, because ffmpeg reads an empty one as a filter it cannot find and ends the run there")]
    public void ARunWithNothingToDoToThePictureAsksForNoFilterAtAll()
    {
        string[] arguments =
        [
            .. FfmpegEncodeInvocation.Arguments(
                Service,
                Profile(resolution: EncodeResolution.AsSource, deinterlace: Deinterlace.Leave),
                EncodeEncoder.Software,
                Machine,
                Source,
                Cores,
                HeadSkip,
                AsItStands),
        ];

        Assert.DoesNotContain("-vf", arguments);
        Assert.DoesNotContain(arguments, argument => argument.Length is 0);
        Assert.Equal("libx264", arguments[Array.IndexOf(arguments, "-c:v") + 1]);
    }

    [Fact]
    public void TheCodecPicksTheEncoderNameOnEitherSide()
    {
        Assert.Contains("libx265", FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H265), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.Contains("libx264", FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H264), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.Contains("hevc_vaapi", FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H265), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.Contains("h264_vaapi", FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H264), EncodeEncoder.Vaapi, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.Contains("hevc_nvenc", FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H265), EncodeEncoder.Nvenc, Machine, Source, Cores, HeadSkip, AsItStands));
        Assert.Contains("h264_nvenc", FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H264), EncodeEncoder.Nvenc, Machine, Source, Cores, HeadSkip, AsItStands));
    }

    private static string FilterIn(EncodeProfile profile, EncodeEncoder encoder)
    {
        IReadOnlyList<string> arguments = FfmpegEncodeInvocation.Arguments(Service, profile, encoder, Machine, Source, Cores, HeadSkip, AsItStands);

        return arguments[arguments.ToList().IndexOf("-vf") + 1];
    }

    [Fact]
    public void WhatIsWrittenOutIsAskedForByTheFileItIsWrittenTo()
        => Assert.Equal(["-f", "mp4", "-movflags", "faststart", Destination], FfmpegEncodeInvocation.Delivery(Destination));

    [Fact]
    public void AnEncoderNobodyOffersIsNotAnEncoder()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => FfmpegEncodeInvocation.Arguments(Service, Profile(), (EncodeEncoder)7, Machine, Source, Cores, HeadSkip, AsItStands));

    [Fact(DisplayName = "the core cap is handed to every stage that counts threads — the decoder, the filters and the encoder — and never as none")]
    public void TheCoreCapIsHandedToEveryStageThatCountsThreads()
    {
        string[] arguments = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, 3, HeadSkip, AsItStands)];

        Assert.Equal(2, arguments.Count(argument => argument == "-threads"));
        Assert.Equal(1, arguments.Count(argument => argument == "-filter_threads"));
        Assert.All(
            arguments.Select((argument, at) => (argument, at)).Where(pair => pair.argument is "-threads" or "-filter_threads"),
            pair => Assert.Equal("3", arguments[pair.at + 1]));
        Assert.True(Array.IndexOf(arguments, "-threads") < Array.IndexOf(arguments, "-i"), "the decoder is told before the input is named");
        Assert.True(Array.LastIndexOf(arguments, "-threads") > Array.IndexOf(arguments, "-c:v"), "the encoder is told after it is named");
        Assert.Throws<ArgumentOutOfRangeException>(() => FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, 0, HeadSkip, AsItStands));
    }

    [Theory]
    [InlineData(EncodeEncoder.Software)]
    [InlineData(EncodeEncoder.Vaapi)]
    [InlineData(EncodeEncoder.Nvenc)]
    public void TheCardIsOpenedThroughTheRenderNodeItIsHandedAndOnlyWhenItEncodes(EncodeEncoder encoder)
    {
        string[] onAnother = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, new MachineSettings { RenderNode = "/dev/dri/renderD130" }, Source, Cores, HeadSkip, AsItStands)];
        string[] expected = encoder is EncodeEncoder.Vaapi ? ["-vaapi_device", "/dev/dri/renderD130"] : [];

        Assert.Equal(expected, onAnother.Where((argument, at) => argument == "-vaapi_device" || (at > 0 && onAnother[at - 1] == "-vaapi_device")));
        Assert.DoesNotContain(onAnother, argument => argument.StartsWith("/dev/dri/", StringComparison.Ordinal) && argument != "/dev/dri/renderD130");
    }

    [Theory]
    [InlineData(EncodeEncoder.Software)]
    [InlineData(EncodeEncoder.Vaapi)]
    [InlineData(EncodeEncoder.Nvenc)]
    public void NoRunIsBuiltWithoutARenderNodeToOpenTheCardThrough(EncodeEncoder encoder)
    {
        Assert.Throws<ArgumentNullException>(
            () => FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, null!, Source, Cores, HeadSkip, AsItStands));
        Assert.Throws<ArgumentException>(
            () => FfmpegEncodeInvocation.Arguments(Service, Profile(), encoder, Machine with { RenderNode = string.Empty }, Source, Cores, HeadSkip, AsItStands));
    }

    [Fact]
    public void ThereIsNothingToEncodeWithoutSomethingToReadFrom()
        => Assert.Throws<ArgumentException>(
            () => FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, string.Empty, Cores, HeadSkip, AsItStands));

    [Fact(DisplayName = "the head skip is the one -ss, it stands after the input as a trim and not before it as a seek, it is written to the microsecond, and neither -output_ts_offset nor -copyts is anywhere near it")]
    public void TheHeadSkipIsTheOneSsAndItStandsAfterTheInput()
    {
        string[] arguments = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, TimeSpan.FromSeconds(0.507200), AsItStands)];
        string[] onTheCard = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Vaapi, Machine, Source, Cores, TimeSpan.Zero, AsItStands)];

        int input = Array.IndexOf(arguments, "-i");
        int skip = Array.IndexOf(arguments, "-ss");

        Assert.Equal(1, arguments.Count(argument => argument == "-ss"));
        Assert.True(skip > input, "the skip is a trim after the input, not a seek before it");
        Assert.True(skip < Array.IndexOf(arguments, "-map"), "the skip is written before anything is mapped");
        Assert.Equal("0.5072", arguments[skip + 1]);
        Assert.Equal("0", onTheCard[Array.IndexOf(onTheCard, "-ss") + 1]);
        Assert.DoesNotContain("-output_ts_offset", arguments);
        Assert.DoesNotContain("-copyts", arguments);
        Assert.DoesNotContain("-start_at_zero", arguments);
        Assert.DoesNotContain("-avoid_negative_ts", arguments);
        Assert.Equal(
            "1.000001",
            FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, TimeSpan.FromSeconds(1.000001), AsItStands)
                .SkipWhile(argument => argument != "-ss").Skip(1).First());
    }

    [Fact(DisplayName = "a head skip beyond the five seconds a run accepts, or before nothing, is refused before a run is built — a broadcast clock handed in as a skip is the seventeen hours")]
    public void AHeadSkipBeyondReachIsRefusedBeforeARunIsBuilt()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, TimeSpan.FromSeconds(5.5), AsItStands));
        Assert.Throws<ArgumentOutOfRangeException>(() => FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, TimeSpan.FromSeconds(62170), AsItStands));
        Assert.Throws<ArgumentOutOfRangeException>(() => FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, TimeSpan.FromSeconds(-0.1), AsItStands));
        _ = FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, TimeSpan.FromSeconds(5), AsItStands);
    }

    [Fact(DisplayName = "every audio stream of the programme is mapped and copied, not the first alone")]
    public void EveryAudioStreamOfTheProgrammeIsMappedAndCopied()
    {
        string[] arguments = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands)];

        Assert.Contains("p:1040:a", arguments);
        Assert.DoesNotContain("p:1040:a:0", arguments);
        Assert.Equal("copy", arguments[Array.IndexOf(arguments, "-c:a") + 1]);
    }

    [Fact(DisplayName = "the sounds a head was read to carry are taken one by one, and with none read every sound of the programme is taken")]
    public void TheSoundsAHeadWasReadToCarryAreTakenOneByOne()
    {
        string[] named = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H264), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands, soundsCarried: [0, 2])];
        string[] unread = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H264), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands)];

        Assert.Equal(["p:1040:v:0", "p:1040:a:0", "p:1040:a:2"], Maps(named));
        Assert.Equal(["p:1040:v:0", "p:1040:a"], Maps(unread));
    }

    [Fact(DisplayName = "a run reads ten seconds and twenty megabytes of the source before it names its streams, the same as the probe that counts the sounds, so a second sound that joins just after the head is counted by both")]
    public void ARunReadsAsFarIntoTheSourceAsTheProbeThatCountsTheSounds()
    {
        string[] run = [.. FfmpegEncodeInvocation.Arguments(Service, Profile(EncodeCodec.H264), EncodeEncoder.Software, Machine, Source, Cores, HeadSkip, AsItStands)];
        string[] probe = [.. FfprobeHeadInvocation.Sounds(Source, Service)];

        Assert.Equal("20000000", run[Array.IndexOf(run, "-probesize") + 1]);
        Assert.Equal("10000000", run[Array.IndexOf(run, "-analyzeduration") + 1]);
        Assert.True(Array.IndexOf(run, "-analyzeduration") < Array.IndexOf(run, "-i"));
        Assert.Equal(run[Array.IndexOf(run, "-probesize") + 1], probe[Array.IndexOf(probe, "-probesize") + 1]);
        Assert.Equal(run[Array.IndexOf(run, "-analyzeduration") + 1], probe[Array.IndexOf(probe, "-analyzeduration") + 1]);
    }

    private static string[] Maps(string[] arguments)
        => [.. arguments.Select((argument, at) => (argument, at)).Where(pair => pair.argument == "-map").Select(pair => arguments[pair.at + 1])];
}

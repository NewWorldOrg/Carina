using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[Trait("Category", "Unit")]
public sealed class FfmpegPlaybackInvocationTests
{
    private static readonly StreamAttributes Interlaced = new(
        new VideoSize(1440, 1080),
        ScanType.Interlaced,
        FrameRate.BroadcastFrames,
        AudioMode.Stereo);

    private static readonly StreamSource Recorded = new("/srv/recordings/a1b2c3.ts");

    private static readonly ServiceId Service = new(1040);

    private const string RenderNode = "/dev/dri/renderD129";

    private static readonly MachineSettings Machine = new() { RenderNode = RenderNode };

    private static readonly SoundPlacement TheWholeFirstStream = SoundPlacement.WholeStream(0);

    private static readonly SoundPlacement TheWholeSecondStream = SoundPlacement.WholeStream(1);

    private static readonly SoundPlacement TheLeftOfTheFirstStream =
        SoundPlacement.OneChannelOf(0, SoundChannel.Left);

    private static readonly SoundPlacement TheRightOfTheFirstStream =
        SoundPlacement.OneChannelOf(0, SoundChannel.Right);

    [Fact]
    public void TheStartingPositionIsGivenBeforeTheInputSoTheSeekHappensBeforeAnythingIsRead()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.FromMinutes(10));

        int position = Where(arguments, "-ss");
        int input = Where(arguments, "-i");

        Assert.True(position >= 0);
        Assert.True(input > position);
        Assert.Equal("600", arguments[position + 1]);
        Assert.Equal(Recorded.Value, arguments[input + 1]);
    }

    [Fact]
    public void APositionBetweenTwoSecondsIsWrittenOutInSecondsAndNotInWhateverTheMachineCallsThem()
    {
        Assert.Equal("90.5", After(Arguments(TimeSpan.FromSeconds(90.5)), "-ss"));
        Assert.Equal("0", After(Arguments(TimeSpan.Zero), "-ss"));
    }

    [Fact]
    public void NothingAskedForBecauseTheLiveInputCannotBeRewoundIsAskedForOfAFileThatCan()
    {
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None);
        IReadOnlyList<string> playing = Arguments(TimeSpan.FromMinutes(1));

        Assert.Contains("-analyzeduration", live);
        Assert.Contains("-probesize", live);
        Assert.Contains("-copyts", live);

        Assert.DoesNotContain("-analyzeduration", playing);
        Assert.DoesNotContain("-probesize", playing);
        Assert.DoesNotContain("-copyts", playing);
        Assert.Equal("discardcorrupt", After(playing, "-fflags"));
    }

    [Fact]
    public void TheTimelineOfWhatIsHandedBackStartsWhereTheViewerAskedRatherThanOnTheBroadcastClock()
    {
        Assert.DoesNotContain("-copyts", Arguments(TimeSpan.FromMinutes(10)));
        Assert.DoesNotContain("-start_at_zero", Arguments(TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void WhatIsPlayedIsTheRecordedServicesPictureAndItsMainSoundAndNothingElseTheMultiplexCarried()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.Zero);

        Assert.Equal(["p:1040:v:0", "p:1040:a:0"], Mapped(arguments));
        Assert.True(Where(arguments, "-map") > Where(arguments, "-i"));
    }

    [Fact]
    public void AViewerWhoNamesNoSoundIsGivenTheOneTheyAlwaysWere()
    {
        Assert.Equal(Arguments(TimeSpan.Zero), Arguments(TimeSpan.Zero, TheWholeFirstStream));
    }

    [Fact]
    public void TheSecondSoundOfTheRecordedServiceIsTakenWhenItIsAskedFor()
    {
        Assert.Equal(["p:1040:v:0", "p:1040:a:1"], Mapped(Arguments(TimeSpan.Zero, TheWholeSecondStream)));
    }

    [Fact]
    public void StillOnlyOneSoundIsBuiltWhenTheSecondOneIsAskedFor()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.FromMinutes(1), TheWholeSecondStream);

        Assert.Equal("aac", After(arguments, "-c:a"));
        Assert.Single(arguments, argument => string.Equals(argument, "-c:a", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("-c:a:", StringComparison.Ordinal));
        Assert.Single(Mapped(arguments), map => map.StartsWith("p:1040:a", StringComparison.Ordinal));
    }

    [Fact]
    public void APlayedRecordingIsGivenTheSameSecondSoundALiveViewerIs()
    {
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Software,
            Machine,
            CaptionOutlet.None,
            TheWholeSecondStream);

        Assert.Equal(Mapped(live), Mapped(Arguments(TimeSpan.FromMinutes(1), TheWholeSecondStream)));
    }

    [Theory(DisplayName = "BR-PD-008: a played recording and a live viewer are given one channel of a stream by the same words")]
    [InlineData(SoundChannel.Left)]
    [InlineData(SoundChannel.Right)]
    public void APlayedRecordingAndALiveViewerAreGivenOneChannelOfAStreamByTheSameWords(SoundChannel channel)
    {
        SoundPlacement placement = SoundPlacement.OneChannelOf(0, channel);
        string[] live =
        [
            .. FfmpegLiveInvocation.Arguments(
                Service,
                LiveProfile.Hd30,
                Interlaced,
                LiveEncoder.Software,
                Machine,
                CaptionOutlet.None,
                placement),
        ];
        string[] played = [.. Arguments(TimeSpan.FromMinutes(1), placement)];

        Assert.Equal(Mapped(live), Mapped(played));
        Assert.Equal(live[live.IndexOf("-c:a")..], played[played.IndexOf("-c:a")..]);
    }

    [Fact]
    public void ASoundTakenFromNowhereIsRefusedBeforeAnythingIsBuilt()
    {
        Assert.Throws<ArgumentNullException>(() => Arguments(TimeSpan.Zero, null!));
    }

    [Fact]
    public void TheWholeOfAStreamIsBuiltWordForWordTheWayItWasBeforeAnySoundCouldBeSplit()
    {
        Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-fflags",
                "discardcorrupt",
                "-ss",
                "60",
                "-i",
                "/srv/recordings/a1b2c3.ts",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a:0",
                "-vf",
                "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1",
                "-c:v",
                "libx264",
                "-preset",
                "veryfast",
                "-tune",
                "zerolatency",
                "-g",
                "60",
                "-sc_threshold",
                "0",
                "-b:v",
                "3000k",
                "-maxrate",
                "3000k",
                "-bufsize",
                "6000k",
                "-c:a",
                "aac",
                "-b:a",
                "192k",
            ],
            Arguments(TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void TheMainSoundOfABroadcastThatPutTwoLanguagesOnOneStreamIsItsLeftChannelInBothEars()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.Zero, TheLeftOfTheFirstStream);

        Assert.Equal(["p:1040:v:0", "p:1040:a:0"], Mapped(arguments));
        Assert.Equal("pan=stereo|c0=c0|c1=c0", After(arguments, "-af"));
        Assert.Single(arguments, argument => string.Equals(argument, "-af", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSecondarySoundOfABroadcastThatPutTwoLanguagesOnOneStreamIsItsRightChannelInBothEars()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.Zero, TheRightOfTheFirstStream);

        Assert.Equal(["p:1040:v:0", "p:1040:a:0"], Mapped(arguments));
        Assert.Equal("pan=stereo|c0=c1|c1=c1", After(arguments, "-af"));
    }

    [Fact]
    public void OneChannelTakenOutOfAStreamIsHandedBackOnBothOfThemRatherThanOnTheSideItCameFrom()
    {
        Assert.Equal(FfmpegPlaybackInvocation.TheLeftChannelInBothEars, "pan=stereo|c0=c0|c1=c0");
        Assert.Equal(FfmpegPlaybackInvocation.TheRightChannelInBothEars, "pan=stereo|c0=c1|c1=c1");
    }

    [Fact]
    public void ChoosingOneChannelOfAStreamChangesNothingElseInTheCommand()
    {
        IReadOnlyList<string> whole = Arguments(TimeSpan.FromMinutes(1));
        IReadOnlyList<string> half = Arguments(TimeSpan.FromMinutes(1), TheLeftOfTheFirstStream);

        Assert.Equal([.. whole, "-af", FfmpegPlaybackInvocation.TheLeftChannelInBothEars], half);
    }

    [Fact]
    public void ALiveViewerIsGivenTheSoundBuiltTheSameWayAPlayedRecordingIs()
    {
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None);
        IReadOnlyList<string> playing = Arguments(TimeSpan.Zero);

        Assert.Equal("aac", After(live, "-c:a"));
        Assert.Equal(After(playing, "-c:a"), After(live, "-c:a"));
        Assert.Equal(After(playing, "-b:a"), After(live, "-b:a"));
        Assert.DoesNotContain("-bsf:a", live);
    }

    [Fact]
    public void APlayedRecordingCarriesTheSameOneSoundALiveViewerIsGiven()
    {
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None);
        IReadOnlyList<string> playing = Arguments(TimeSpan.FromMinutes(1));

        Assert.Equal(Mapped(live), Mapped(playing));
        Assert.DoesNotContain("p:1040:a", Mapped(playing));
    }

    [Fact]
    public void ThePictureIsBuiltTheSameWayItIsBuiltForALiveViewer()
    {
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None);
        IReadOnlyList<string> playing = Arguments(TimeSpan.FromMinutes(1));

        Assert.Equal(After(live, "-vf"), After(playing, "-vf"));
        Assert.Equal(After(live, "-c:v"), After(playing, "-c:v"));
        Assert.Equal(After(live, "-b:v"), After(playing, "-b:v"));
    }

    [Fact]
    public void TheSoundIsEncodedAgainSoThatADamagedFrameInTheRecordingNeverReachesTheBrowser()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.Zero);

        Assert.Equal("aac", After(arguments, "-c:a"));
        Assert.Equal("192k", After(arguments, "-b:a"));
        Assert.DoesNotContain("copy", arguments);
    }

    [Fact]
    public void TheSoundIsGivenBackAtTheRateItWasBroadcastAtRatherThanAtWhateverTextWasHandedIn()
    {
        Assert.Equal(192, FfmpegLiveInvocation.SoundKilobitsPerSecond);
        Assert.Equal(
            FormattableString.Invariant($"{FfmpegLiveInvocation.SoundKilobitsPerSecond}k"),
            After(Arguments(TimeSpan.Zero), "-b:a"));
    }

    [Fact]
    public void NothingReshapesASoundTakenWholeSoASurroundRecordingKeepsItsChannels()
    {
        foreach (IReadOnlyList<string> arguments in new[]
        {
            Arguments(TimeSpan.Zero),
            Arguments(TimeSpan.Zero, TheWholeSecondStream),
        })
        {
            Assert.DoesNotContain("-bsf:a", arguments);
            Assert.DoesNotContain("-ac", arguments);
            Assert.DoesNotContain("-ar", arguments);
            Assert.DoesNotContain("-af", arguments);
            Assert.DoesNotContain("-filter:a", arguments);
            Assert.DoesNotContain("-channel_layout", arguments);
        }
    }

    [Fact]
    public void BrKd027APacketTheStreamItselfSaysArrivedBrokenIsThrownAwayBeforeAnythingIsDecoded()
    {
        IReadOnlyList<string> arguments = Arguments(TimeSpan.FromMinutes(1));

        Assert.Equal("discardcorrupt", After(arguments, "-fflags"));
        Assert.True(Where(arguments, "-fflags") < Where(arguments, "-i"));
    }

    [Fact]
    public void ACardIsNamedBeforeTheInputWhenTheCardIsWhatEncodes()
    {
        IReadOnlyList<string> arguments = FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Vaapi,
            Machine,
            Recorded,
            TimeSpan.FromMinutes(1),
            TheWholeFirstStream);

        Assert.Equal(RenderNode, After(arguments, "-vaapi_device"));
        Assert.True(Where(arguments, "-vaapi_device") < Where(arguments, "-i"));
        Assert.Contains("h264_vaapi", arguments);
    }

    [Fact]
    public void AnNvidiaCardIsOpenedAsTheCudaDeviceBeforeTheInputWhenItIsWhatEncodes()
    {
        IReadOnlyList<string> arguments = FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Nvenc,
            Machine,
            Recorded,
            TimeSpan.FromMinutes(1),
            TheWholeFirstStream);

        Assert.Equal("cuda=cu", After(arguments, "-init_hw_device"));
        Assert.Equal("cu", After(arguments, "-filter_hw_device"));
        Assert.True(Where(arguments, "-init_hw_device") < Where(arguments, "-i"));
        Assert.Contains("h264_nvenc", arguments);
        Assert.EndsWith("format=nv12,hwupload_cuda", After(arguments, "-vf"), StringComparison.Ordinal);
        Assert.DoesNotContain("-vaapi_device", arguments);
    }

    [Theory(DisplayName = "a recording is encoded on the card in the format asked for, by the words a live viewer's picture is, all but the ones that forbid B-frames")]
    [InlineData(LiveEncoder.Vaapi, VideoCodec.H264)]
    [InlineData(LiveEncoder.Vaapi, VideoCodec.H265)]
    [InlineData(LiveEncoder.Vaapi, VideoCodec.Av1)]
    [InlineData(LiveEncoder.Nvenc, VideoCodec.H264)]
    [InlineData(LiveEncoder.Nvenc, VideoCodec.H265)]
    [InlineData(LiveEncoder.Nvenc, VideoCodec.Av1)]
    public void ARecordingIsEncodedInTheFormatAskedForByTheWordsALiveViewersPictureIsAllButTheOnesThatForbidBFrames(LiveEncoder card, VideoCodec format)
    {
        IReadOnlyList<string> playing = FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            card,
            Machine,
            Recorded,
            TimeSpan.FromMinutes(1),
            TheWholeFirstStream,
            format);
        IReadOnlyList<string> live = FfmpegLiveInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            card,
            Machine,
            CaptionOutlet.None,
            TheWholeFirstStream,
            format);

        string[] liveEncoder = [.. live.Skip(Where(live, "-c:v")).Take(Where(live, "-c:a") - Where(live, "-c:v"))];
        int forbidden = Where(liveEncoder, "-bf");

        Assert.Equal(["-bf", "0"], liveEncoder.Skip(forbidden).Take(2));
        Assert.Equal(
            [.. liveEncoder.Take(forbidden), .. liveEncoder.Skip(forbidden + 2)],
            playing.Skip(Where(playing, "-c:v")).Take(Where(playing, "-c:a") - Where(playing, "-c:v")));
    }

    [Theory(DisplayName = "the card playing a recording is told nothing about B-frames, since nobody is waiting on a live first fragment")]
    [InlineData(LiveEncoder.Vaapi, VideoCodec.H264)]
    [InlineData(LiveEncoder.Vaapi, VideoCodec.H265)]
    [InlineData(LiveEncoder.Vaapi, VideoCodec.Av1)]
    [InlineData(LiveEncoder.Nvenc, VideoCodec.H264)]
    [InlineData(LiveEncoder.Nvenc, VideoCodec.H265)]
    [InlineData(LiveEncoder.Nvenc, VideoCodec.Av1)]
    public void TheCardPlayingARecordingIsToldNothingAboutBFrames(LiveEncoder card, VideoCodec format)
    {
        IReadOnlyList<string> playing = FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            card,
            Machine,
            Recorded,
            TimeSpan.FromMinutes(1),
            TheWholeFirstStream,
            format);

        Assert.DoesNotContain("-bf", playing);
    }

    [Fact]
    public void ARecordingPlayedOnTheCardIsBuiltWordForWordTheWayItWasBeforeALiveCardStoppedMakingBFrames()
    {
        Assert.Equal(
            [
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-vaapi_device",
                RenderNode,
                "-fflags",
                "discardcorrupt",
                "-ss",
                "60",
                "-i",
                "/srv/recordings/a1b2c3.ts",
                "-map",
                "p:1040:v:0",
                "-map",
                "p:1040:a:0",
                "-vf",
                "bwdif=mode=send_frame,scale=1280:720:flags=bicubic,setsar=1,format=nv12,hwupload",
                "-c:v",
                "h264_vaapi",
                "-g",
                "60",
                "-rc_mode",
                "CQP",
                "-qp",
                "24",
                "-c:a",
                "aac",
                "-b:a",
                "192k",
            ],
            FfmpegPlaybackInvocation.Arguments(
                Service,
                LiveProfile.Hd30,
                Interlaced,
                LiveEncoder.Vaapi,
                Machine,
                Recorded,
                TimeSpan.FromMinutes(1),
                TheWholeFirstStream));
    }

    [Fact(DisplayName = "a recording played without naming a format is encoded in H.264, as it always was")]
    public void ARecordingPlayedWithoutNamingAFormatIsEncodedInH264()
    {
        Assert.Equal(
            FfmpegPlaybackInvocation.Arguments(
                Service,
                LiveProfile.Hd30,
                Interlaced,
                LiveEncoder.Vaapi,
                Machine,
                Recorded,
                TimeSpan.Zero,
                TheWholeFirstStream,
                VideoCodec.H264),
            FfmpegPlaybackInvocation.Arguments(
                Service,
                LiveProfile.Hd30,
                Interlaced,
                LiveEncoder.Vaapi,
                Machine,
                Recorded,
                TimeSpan.Zero,
                TheWholeFirstStream));
    }

    [Fact]
    public void TheProcessorEncodingOpensNoCard()
    {
        IReadOnlyList<string> arguments = FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Software,
            Machine,
            Recorded,
            TimeSpan.Zero,
            TheWholeFirstStream);

        Assert.DoesNotContain("-vaapi_device", arguments);
        Assert.DoesNotContain("-init_hw_device", arguments);
    }

    [Theory]
    [InlineData(LiveEncoder.Software)]
    [InlineData(LiveEncoder.Vaapi)]
    [InlineData(LiveEncoder.Nvenc)]
    public void NoCommandIsBuiltWithoutARenderNodeToOpenTheCardThrough(LiveEncoder encoder)
    {
        Assert.Throws<ArgumentNullException>(() => FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            encoder,
            null!,
            Recorded,
            TimeSpan.Zero,
            TheWholeFirstStream));
        Assert.Throws<ArgumentException>(() => FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            encoder,
            Machine with { RenderNode = string.Empty },
            Recorded,
            TimeSpan.Zero,
            TheWholeFirstStream));
    }

    [Fact]
    public void WhatIsHandedBackIsTheSameFragmentedContainerALiveViewerIsHandedBackWithItsClockStartedAfresh()
    {
        Assert.Equal(
            ["-f", "mp4", "-movflags", "empty_moov+default_base_moof+delay_moov", "-frag_duration", "200000", "pipe:1"],
            FfmpegLiveInvocation.DeliveryFromTheStart());
    }

    [Fact]
    public void ARecordingIsPlayedFromSomewhereInItRatherThanFromBeforeItStarted()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Arguments(TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentNullException>(() => FfmpegPlaybackInvocation.Arguments(
            null!,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Software,
            Machine,
            Recorded,
            TimeSpan.Zero,
            TheWholeFirstStream));
        Assert.Throws<ArgumentNullException>(() => FfmpegPlaybackInvocation.Arguments(
            Service,
            null!,
            Interlaced,
            LiveEncoder.Software,
            Machine,
            Recorded,
            TimeSpan.Zero,
            TheWholeFirstStream));
        Assert.Throws<ArgumentNullException>(() => FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Software,
            Machine,
            null!,
            TimeSpan.Zero,
            TheWholeFirstStream));
        Assert.Throws<ArgumentOutOfRangeException>(() => FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            (LiveEncoder)99,
            Machine,
            Recorded,
            TimeSpan.Zero,
            TheWholeFirstStream));
    }

    private static int Where(IReadOnlyList<string> arguments, string option)
    {
        for (int at = 0; at < arguments.Count; at++)
        {
            if (string.Equals(arguments[at], option, StringComparison.Ordinal))
            {
                return at;
            }
        }

        return -1;
    }

    private static string After(IReadOnlyList<string> arguments, string option)
    {
        int at = Where(arguments, option);

        Assert.True(at >= 0, $"nothing in the command names {option}");

        return arguments[at + 1];
    }

    private static IReadOnlyList<string> Arguments(TimeSpan from)
        => Arguments(from, TheWholeFirstStream);

    private static IReadOnlyList<string> Arguments(TimeSpan from, SoundPlacement sound)
        => FfmpegPlaybackInvocation.Arguments(
            Service,
            LiveProfile.Hd30,
            Interlaced,
            LiveEncoder.Software,
            Machine,
            Recorded,
            from,
            sound);

    private static string[] Mapped(IReadOnlyList<string> arguments)
        =>
        [
            .. arguments
                .Select((argument, at) => (argument, at))
                .Where(pair => string.Equals(pair.argument, "-map", StringComparison.Ordinal))
                .Select(pair => arguments[pair.at + 1]),
        ];
}

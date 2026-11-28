using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[CollectionDefinition(nameof(PipesOfTheWholeProcess), DisableParallelization = true)]
public sealed class PipesOfTheWholeProcess;

[Trait("Category", "Unit")]
[Collection(nameof(PipesOfTheWholeProcess))]
[SupportedOSPlatform("linux")]
public sealed class LiveTranscoderFactoryTests : IDisposable
{
    private static readonly StreamAttributes Interlaced = new(
        new VideoSize(1440, 1080),
        ScanType.Interlaced,
        FrameRate.BroadcastFrames,
        AudioMode.Stereo);

    private static readonly ServiceId Service = new(1040);

    private const string RenderNode = "/dev/dri/renderD129";

    private static readonly MachineSettings Machine = new() { RenderNode = RenderNode };

    private readonly StandIns standIns = new();

    private readonly TranscodeBudget budget = new(new TranscodeBudgetSettings { AtOnce = 2 });

    public void Dispose() => standIns.Dispose();

    [Fact]
    public async Task TheCommandTheProgrammeIsHandedIsTheOneTheProfileAsksFor()
    {
        string said = standIns.Named("arguments");

        await using ILiveTranscoder running = await Started(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"),
            LiveEncoder.Software);

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);

        Assert.Equal(
            [
                .. FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.None),
                .. FfmpegLiveInvocation.Delivery(),
                .. FfmpegLiveInvocation.StillDelivery(Service, LiveProfile.Hd30, Interlaced, Assert.Single(PipesOfTheirOwn(handed))),
            ],
            handed);
    }

    [Theory]
    [InlineData(LiveProbe.Brief)]
    [InlineData(LiveProbe.Thorough)]
    public async Task TheCommandReadsAsMuchOfTheInputBeforeDecodingAsItWasAskedTo(LiveProbe probe)
    {
        string said = standIns.Named("arguments");

        LiveTranscoderStart start = await Starting(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"),
            LiveEncoder.Software,
            probe: probe);

        Assert.True(start.Running, start.Note);

        await using ILiveTranscoder running = start.Transcoder!;

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);

        Assert.Equal(FfmpegLiveInvocation.ProbedBytes(probe), handed[Array.IndexOf(handed, "-probesize") + 1]);
    }

    [Fact]
    public async Task TheCommandNamesTheServiceWhosePictureAndSoundsItIsToTake()
    {
        string said = standIns.Named("arguments");

        await using ILiveTranscoder running = await Started(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"),
            LiveEncoder.Software);

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);

        Assert.Contains("p:1040:v:0", handed);
        Assert.Contains("p:1040:a:0", handed);
    }

    [Fact]
    public async Task TheEncoderThatWasChosenIsTheEncoderTheCommandNames()
    {
        string said = standIns.Named("arguments");

        await using ILiveTranscoder running = await Started(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"),
            LiveEncoder.Vaapi);

        await running.Input.DisposeAsync();
        await running.Completion;

        Assert.Equal(LiveEncoder.Vaapi, running.Encoder.Encoder);
        Assert.Contains("h264_vaapi", File.ReadAllLines(said));
    }

    [Fact]
    public async Task TheCardIsOpenedThroughTheRenderNodeTheMachineIsSetTo()
    {
        string said = standIns.Named("arguments");

        await using ILiveTranscoder running = await Started(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"),
            LiveEncoder.Vaapi);

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);

        Assert.Equal(RenderNode, handed[Array.IndexOf(handed, "-vaapi_device") + 1]);
    }

    [Theory(DisplayName = "the command names the format the viewer asked for, encoded on the card")]
    [InlineData(VideoCodec.H265, "hevc_vaapi")]
    [InlineData(VideoCodec.Av1, "av1_vaapi")]
    public async Task TheCommandNamesTheFormatTheViewerAskedFor(VideoCodec format, string encoder)
    {
        string said = standIns.Named("arguments");

        LiveTranscoderStart start = await Starting(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"),
            LiveEncoder.Vaapi,
            format: format,
            offered: VideoCodecs.InOrder);

        Assert.True(start.Running, start.Note);

        await using ILiveTranscoder running = start.Transcoder!;

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);

        Assert.Equal(
            [
                .. FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Vaapi, Machine, CaptionOutlet.None, SoundPlacement.WholeStream(0), format),
                .. FfmpegLiveInvocation.Delivery(),
                .. FfmpegLiveInvocation.StillDelivery(Service, LiveProfile.Hd30, Interlaced, Assert.Single(PipesOfTheirOwn(handed))),
            ],
            handed);
        Assert.Contains(encoder, handed);
    }

    [Theory(DisplayName = "a format this machine does not encode is refused before a place in the budget is taken or a programme started")]
    [InlineData(VideoCodec.H265)]
    [InlineData(VideoCodec.Av1)]
    public async Task AFormatThisMachineDoesNotEncodeIsRefused(VideoCodec format)
    {
        string started = standIns.Named("started");

        LiveTranscoderStart start = await Starting(
            standIns.Script($"touch {started}; cat > /dev/null"),
            LiveEncoder.Vaapi,
            format: format,
            offered: [VideoCodec.H264]);

        Assert.False(start.Running);
        Assert.Equal(TranscoderFault.Refused, start.Fault);
        Assert.Contains(VideoCodecs.NameOf(format), start.Note, StringComparison.Ordinal);
        Assert.Equal(0, budget.Running);
        Assert.False(File.Exists(started));
    }

    [Fact]
    public async Task WhatIsWrittenInComesOutAgain()
    {
        await using ILiveTranscoder running = await Started(standIns.Script("cat"), LiveEncoder.Software);

        byte[] sent = Enumerable.Range(0, 188 * 100).Select(at => (byte)(at % 251)).ToArray();

        Task writing = WriteAndClose(running, sent);
        byte[] received = await ReadAll(running.Output);

        await writing;

        Assert.Equal(sent, received);
        Assert.True((await running.Completion).RanToTheEnd);
    }

    [Fact]
    public async Task ATranscoderDrawnToTheEndOfWhatItWroteLeavesNoDeadlineOnTheClock()
    {
        HandTurnedClock clock = new();

        await using ILiveTranscoder running = await Started(
            standIns.Script("cat > /dev/null"),
            LiveEncoder.Software,
            captions: CaptionOutlet.Drawn,
            clock: clock);

        await running.Input.DisposeAsync();

        Assert.True((await running.Completion).RanToTheEnd);
        Assert.Equal(0, clock.Pending);
    }

    [Fact]
    public async Task AProgrammeThatIsNotOnThisMachineIsSaidToBeMissingAndNamesNoPath()
    {
        LiveTranscoderStart start = await Starting(standIns.Named("no-such-programme"), LiveEncoder.Software);

        Assert.False(start.Running);
        Assert.Equal(TranscoderFault.ProgrammeMissing, start.Fault);
        Assert.NotEmpty(start.Note);
        Assert.DoesNotContain('/', start.Note);
    }

    [Fact]
    public async Task WhatTheProgrammeComplainedOfIsKeptAndReadBackWithItsCode()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script("printf '%s\\n' 'Invalid data found when processing input' >&2; exit 183"),
            LiveEncoder.Software);

        TranscoderExit ended = await running.Completion;

        Assert.False(ended.RanToTheEnd);
        Assert.Equal(TranscoderFault.Refused, ended.Fault);
        Assert.Equal(183, ended.ExitCode);
        Assert.Contains("Invalid data found", ended.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyWhatTheProgrammeMarkedAsAnErrorIsKeptOfWhatItSaid()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script(
                "printf '%s\\n' '[info] Input #0, mpegts, from pipe' '[mpegts @ 0x1] [warning] Could not find codec parameters' "
                + "'Consider increasing the probesize' '[fatal] Stream map matches no streams.' 'To ignore this, add a trailing mark.' "
                + "'[error] Error opening output files: Invalid argument' >&2; exit 234"),
            LiveEncoder.Software);

        TranscoderExit ended = await running.Completion;

        Assert.Equal(
            "Stream map matches no streams.\nTo ignore this, add a trailing mark.\nError opening output files: Invalid argument",
            ended.Note);
    }

    [Fact]
    public async Task TheTranscoderIsMarkedAsHavingReadItsInputWhenTheProgrammeSaysWhatTheInputHolds()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script("printf '%s\\n' '[mpegts @ 0x1] [warning] Could not find codec parameters' >&2; sleep 0.2; "
                + "printf '%s\\n' \"[info] Input #0, mpegts, from 'pipe:0':\" >&2; cat > /dev/null"),
            LiveEncoder.Software);

        await running.Probed.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(running.Completion.IsCompleted);
    }

    [Fact]
    public async Task ATranscoderWhoseProgrammeNeverSaidWhatItsInputHoldsIsNeverMarkedAsHavingReadIt()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script("printf '%s\\n' '[fatal] Stream map matches no streams.' >&2; exit 234"),
            LiveEncoder.Software);

        await running.Completion;

        Assert.False(running.Probed.IsCompleted);
    }

    [Fact]
    public async Task WhatTheProgrammeComplainedOfNamesNoPathOnThisMachine()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script("printf '%s\\n' 'Error opening output /srv/recordings/k-1.ts: No such file' >&2; exit 1"),
            LiveEncoder.Software);

        TranscoderExit ended = await running.Completion;

        Assert.DoesNotContain('/', ended.Note);
        Assert.Contains("Error opening output", ended.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgrammeThatNeverStopsComplainingDoesNotFillThisProcessUp()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script("i=0; while [ $i -lt 5000 ]; do printf 'line %s\\n' \"$i\" >&2; i=$((i+1)); done; exit 1"),
            LiveEncoder.Software);

        TranscoderExit ended = await running.Completion;

        Assert.True(ended.Note.Length <= TranscoderNote.Longest);
        Assert.Contains("line 4999", ended.Note, StringComparison.Ordinal);
        Assert.DoesNotContain("line 0\n", ended.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATranscoderThatIsCalledOffLeavesNothingRunning()
    {
        string pids = standIns.Named("pids");

        using var callingOff = new CancellationTokenSource();

        ILiveTranscoder running = await Started(
            standIns.Script($"echo $$ > {pids}; sleep 60 & echo $! >> {pids}; wait"),
            LiveEncoder.Software,
            callingOff.Token);

        await WaitFor(pids, 2);
        await callingOff.CancelAsync();

        TranscoderExit ended = await running.Completion;
        await running.DisposeAsync();

        Assert.Equal(TranscoderFault.CalledOff, ended.Fault);
        Assert.True(await standIns.NothingIsLeftOf(Read(pids)));
    }

    [Fact]
    public async Task AProgrammeThatDiesOfItsOwnAccordWhileBeingCalledOffSaysHowItEndedRatherThanThatItWasCalledOff()
    {
        string running = standIns.Named("running");

        using var callingOff = new CancellationTokenSource();

        ILiveTranscoder transcoder = await Started(
            standIns.Script($"printf '%s\\n' '[panic] An assertion failed' >&2; touch {running}; sleep 0.5; exit 134"),
            LiveEncoder.Software,
            callingOff.Token);

        await Eventually.Happens(() => File.Exists(running), "the stand-in is running");
        await callingOff.CancelAsync();

        TranscoderExit ended = await transcoder.Completion;
        await transcoder.DisposeAsync();

        Assert.Equal(TranscoderFault.Refused, ended.Fault);
        Assert.Equal(134, ended.ExitCode);
        Assert.Contains("An assertion failed", ended.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATranscoderThatWillNotStopWhenTheInputEndsIsStoppedAnyway()
    {
        string pids = standIns.Named("pids");

        ILiveTranscoder running = await Started(
            standIns.Script($"echo $$ > {pids}; sleep 60 & echo $! >> {pids}; wait"),
            LiveEncoder.Software,
            grace: TimeSpan.FromMilliseconds(250));

        await WaitFor(pids, 2);
        await running.DisposeAsync();

        Assert.True(await standIns.NothingIsLeftOf(Read(pids)));
    }

    [Fact]
    public async Task ATranscoderThatEndedOnItsOwnIsDisposedOfWithoutComplaint()
    {
        ILiveTranscoder running = await Started(standIns.Script("exit 0"), LiveEncoder.Software);

        Assert.True((await running.Completion).RanToTheEnd);

        await running.DisposeAsync();
        await running.DisposeAsync();

        Assert.Equal(0, budget.Running);
    }

    [Fact]
    public async Task ATranscoderThatHasBeenLetGoNoLongerHandsOutItsStreams()
    {
        ILiveTranscoder running = await Started(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        await running.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => running.Output);
        Assert.Throws<ObjectDisposedException>(() => running.Input);
    }

    [Fact]
    public async Task ATranscoderTakesAPlaceInTheBudgetForAsLongAsItRuns()
    {
        await using ILiveTranscoder first = await Started(standIns.Script("cat > /dev/null"), LiveEncoder.Software);
        ILiveTranscoder second = await Started(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        Assert.Equal(2, budget.Running);

        LiveTranscoderStart third = await Starting(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        Assert.False(third.Running);
        Assert.Equal(TranscoderFault.TooManyAlready, third.Fault);
        Assert.Equal(2, third.Ceiling!.Running);
        Assert.Equal(2, third.Ceiling.AtOnce);
        Assert.Contains("2 transcoder", third.Note, StringComparison.Ordinal);

        await second.Input.DisposeAsync();
        await second.Completion;

        Assert.Equal(2, budget.Running);

        await second.DisposeAsync();

        Assert.Equal(1, budget.Running);

        await using ILiveTranscoder next = await Started(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        Assert.Equal(2, budget.Running);
    }

    [Fact]
    public async Task ARecordingBeingPlayedTakesThePlaceALivePictureWould()
    {
        using ITranscodeSeat playing = budget.Claim(TranscodePurpose.Playback).Seat!;
        await using ILiveTranscoder live = await Started(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        LiveTranscoderStart refused = await Starting(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        Assert.Equal(TranscoderFault.TooManyAlready, refused.Fault);
        Assert.Equal(2, budget.Running);
    }

    [Fact]
    public async Task AProgrammeThatWouldNotStartHandsItsPlaceStraightBack()
    {
        LiveTranscoderStart start = await Starting(standIns.Named("no-such-programme"), LiveEncoder.Software);

        Assert.False(start.Running);
        Assert.Null(start.Ceiling);
        Assert.Equal(0, budget.Running);
    }

    [Fact]
    public async Task AskedForCaptionsTheCommandNamesAPipeOfItsOwnForThemAndTheProgrammeInheritsIt()
    {
        string said = standIns.Named("arguments");
        string fds = standIns.Named("fds");

        await using ILiveTranscoder running = await Started(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; ls /proc/$$/fd > {fds}; cat > /dev/null"),
            LiveEncoder.Software,
            captions: CaptionOutlet.Drawn);

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);
        int[] pipes = PipesOfTheirOwn(handed);

        Assert.Equal(2, pipes.Length);
        Assert.Equal(
            [
                .. FfmpegLiveInvocation.Arguments(Service, LiveProfile.Hd30, Interlaced, LiveEncoder.Software, Machine, CaptionOutlet.Drawn),
                .. FfmpegLiveInvocation.Delivery(),
                .. FfmpegLiveInvocation.StillDelivery(Service, LiveProfile.Hd30, Interlaced, pipes[0]),
                .. FfmpegLiveInvocation.CaptionDelivery(Service, pipes[1]),
            ],
            handed);
        Assert.Contains(pipes[1].ToString(CultureInfo.InvariantCulture), File.ReadAllLines(fds));
        Assert.True(running.Captions.Completion.IsCompleted);
    }

    [Fact]
    public async Task BrPd007WhatTheProgrammeWritesToTheCaptionPipeComesOutAsCaptionsStampedByTheFrame()
    {
        string nut = standIns.Named("captions.nut");
        byte[] rgba = new byte[2 * 2 * 4];

        rgba[3] = 0xff;
        File.WriteAllBytes(nut, NutFramesTests.Written.Of(90_000, [(180_000L, RgbaPngTests.Encoded(rgba, new VideoSize(2, 2), 0))]));

        await using ILiveTranscoder running = await Started(
            standIns.Script($"for a in \"$@\"; do case $a in pipe:[2-9]*|pipe:[1-9][0-9]*) fd=${{a#pipe:}};; esac; done; cat {nut} > /proc/self/fd/$fd; cat > /dev/null"),
            LiveEncoder.Software,
            captions: CaptionOutlet.Drawn,
            attributes: new StreamAttributes(new VideoSize(2, 2), ScanType.Interlaced, FrameRate.BroadcastFrames, AudioMode.Stereo));

        using CancellationTokenSource patience = new(Eventually.Patience);
        LiveFrame drawn = await running.Captions.ReadAsync(patience.Token);

        Assert.Equal(LiveChannel.Caption, drawn.Channel);
        Assert.Equal(180_000UL, drawn.Pts.Value);
        Assert.Equal((0, 0, 1, 1), (LiveCaptions.PictureOf(drawn)!.Left, LiveCaptions.PictureOf(drawn)!.Top, LiveCaptions.PictureOf(drawn)!.Width, LiveCaptions.PictureOf(drawn)!.Height));

        await running.Input.DisposeAsync();
        await running.Completion;
        await running.Captions.Completion.WaitAsync(Eventually.Patience);
    }

    [Fact]
    public async Task ACaptionPipeNobodyWritesToEndsWithTheProgrammeAndTheProgrammeIsNeverRefusedForIt()
    {
        await using ILiveTranscoder running = await Started(
            standIns.Script("cat > /dev/null"),
            LiveEncoder.Software,
            captions: CaptionOutlet.Drawn);

        Assert.False(running.Captions.Completion.IsCompleted);

        await running.Input.DisposeAsync();

        Assert.True((await running.Completion).RanToTheEnd);
        await running.Captions.Completion.WaitAsync(Eventually.Patience);
    }

    [Fact]
    public async Task ACaptionPipeSomebodyElseStillHoldsEndsWithTheProgrammeAfterTheGrace()
    {
        string pids = standIns.Named("pids");

        ILiveTranscoder running = await Started(
            standIns.Script($"for a in \"$@\"; do case $a in pipe:[2-9]*|pipe:[1-9][0-9]*) fd=${{a#pipe:}};; esac; done; sleep 60 > /proc/self/fd/$fd 2> /dev/null < /dev/null & echo $! > {pids}; exit 0"),
            LiveEncoder.Software,
            grace: TimeSpan.FromMilliseconds(300),
            captions: CaptionOutlet.Drawn);

        await WaitFor(pids, 1);

        TranscoderExit ended = await running.Completion.WaitAsync(Eventually.Patience);

        Assert.True(ended.RanToTheEnd);
        await running.Captions.Completion.WaitAsync(Eventually.Patience);

        await running.DisposeAsync();

        foreach (int holder in Read(pids))
        {
            try
            {
                Process.GetProcessById(holder).Kill();
            }
            catch (ArgumentException)
            {
            }
        }
    }

    [Fact]
    public async Task ATranscoderLetGoWhileItStillHasCaptionsToWriteIsReadToTheEndAndStopsOnItsOwn()
    {
        string ended = standIns.Named("ended");
        HandTurnedClock clock = new();

        ILiveTranscoder running = await Started(
            standIns.Script($"for a in \"$@\"; do case $a in pipe:[2-9]*|pipe:[1-9][0-9]*) fd=${{a#pipe:}};; esac; done; cat > /dev/null; head -c 1048576 /dev/zero > /proc/self/fd/$fd; echo $$ > {ended}; exit 0"),
            LiveEncoder.Software,
            captions: CaptionOutlet.Drawn,
            clock: clock);

        await running.DisposeAsync().AsTask().WaitAsync(Eventually.Patience);

        Assert.Single(Read(ended));
    }

    [Fact]
    public async Task ATranscoderLetGoWhoseCaptionPipeSomebodyElseStillHoldsIsLetGoAfterTheGrace()
    {
        string pids = standIns.Named("pids");

        ILiveTranscoder running = await Started(
            standIns.Script($"for a in \"$@\"; do case $a in pipe:[2-9]*|pipe:[1-9][0-9]*) fd=${{a#pipe:}};; esac; done; (sleep 60 > /proc/self/fd/$fd 2> /dev/null < /dev/null & echo $! > {pids}); cat > /dev/null; sleep 60"),
            LiveEncoder.Software,
            grace: TimeSpan.FromMilliseconds(250),
            captions: CaptionOutlet.Drawn);

        await WaitFor(pids, 1);

        try
        {
            await running.DisposeAsync().AsTask().WaitAsync(Eventually.Patience);
        }
        finally
        {
            KillAll(Read(pids));
        }
    }

    [Fact]
    public async Task WithoutCaptionsNoPipeIsOpenedForThemAndTheCaptionsAreOverBeforeTheyBegin()
    {
        string said = standIns.Named("arguments");

        await using ILiveTranscoder running = await Started(standIns.Script($"printf '%s\\n' \"$@\" > {said}; cat > /dev/null"), LiveEncoder.Software);

        await running.Input.DisposeAsync();
        await running.Completion;

        string[] handed = File.ReadAllLines(said);

        Assert.DoesNotContain("-filter_complex", handed);
        Assert.DoesNotContain("png", handed);
        Assert.Single(PipesOfTheirOwn(handed));
        Assert.True(running.Captions.Completion.IsCompleted);
    }

    [Fact]
    public async Task TheCommandNamesAPipeOfItsOwnForTheStillAndTheProgrammeInheritsIt()
    {
        string said = standIns.Named("arguments");
        string fds = standIns.Named("fds");

        await using ILiveTranscoder running = await Started(
            standIns.Script($"printf '%s\\n' \"$@\" > {said}; ls /proc/$$/fd > {fds}; cat > /dev/null"),
            LiveEncoder.Software);

        await running.Input.DisposeAsync();
        await running.Completion;

        int still = Assert.Single(PipesOfTheirOwn(File.ReadAllLines(said)));

        Assert.True(still > 2);
        Assert.Contains(still.ToString(CultureInfo.InvariantCulture), File.ReadAllLines(fds));
    }

    [Fact]
    public async Task WhatTheProgrammeWritesToTheStillPipeComesOutAsTheStillStampedByItsFrameBeforeTheProgrammeEnds()
    {
        string nut = standIns.Named("still.nut");
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, 0xff, 0xd9];

        File.WriteAllBytes(nut, NutFramesTests.Written.Of(90_000, [(270_000L, jpeg)]));

        await using ILiveTranscoder running = await Started(
            standIns.Script($"for a in \"$@\"; do case $a in pipe:[2-9]*|pipe:[1-9][0-9]*) fd=${{a#pipe:}};; esac; done; cat {nut} > /proc/self/fd/$fd; cat > /dev/null"),
            LiveEncoder.Software);

        LiveStill made = await running.Still.WaitAsync(Eventually.Patience);

        Assert.False(running.Completion.IsCompleted);
        Assert.NotNull(made.Frame);
        Assert.Equal(LiveChannel.Still, made.Frame.Channel);
        Assert.Equal(270_000UL, made.Frame.Pts.Value);
        Assert.Equal(jpeg, made.Frame.Payload.ToArray());

        await running.Input.DisposeAsync();
        Assert.True((await running.Completion).RanToTheEnd);
    }

    [Fact]
    public async Task AStillPipeNobodyWritesToEndsWithTheProgrammeAsNoStillAndTheProgrammeIsNeverRefusedForIt()
    {
        await using ILiveTranscoder running = await Started(standIns.Script("cat > /dev/null"), LiveEncoder.Software);

        Assert.False(running.Still.IsCompleted);

        await running.Input.DisposeAsync();

        Assert.True((await running.Completion).RanToTheEnd);
        Assert.Null((await running.Still.WaitAsync(Eventually.Patience)).Frame);
    }

    [Fact]
    public async Task ATranscoderLetGoBeforeItWroteAStillSaysItWroteNone()
    {
        ILiveTranscoder running = await Started(standIns.Script("cat > /dev/null; sleep 60"), LiveEncoder.Software, grace: TimeSpan.FromMilliseconds(300));

        await running.DisposeAsync().AsTask().WaitAsync(Eventually.Patience);

        Assert.Null((await running.Still.WaitAsync(Eventually.Patience)).Frame);
    }

    [Fact]
    public async Task ACommandThatCannotBeBuiltLeavesNoPipeOpenAndHandsItsPlaceBack()
    {
        const int Attempts = 50;
        string started = standIns.Named("started");
        string programme = standIns.Script($"touch {started}; cat > /dev/null");
        int before = PipesThisProcessHolds();

        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Starting(
                programme,
                LiveEncoder.Software,
                captions: CaptionOutlet.Drawn,
                format: VideoCodec.H265,
                offered: [VideoCodec.H264, VideoCodec.H265]));
        }

        Assert.True(PipesThisProcessHolds() - before < Attempts, "the pipes made for a command that was never built are still open");
        Assert.Equal(0, budget.Running);
        Assert.False(File.Exists(started));
    }

    private static int PipesThisProcessHolds()
        => new DirectoryInfo("/proc/self/fd")
            .EnumerateFileSystemInfos()
            .Count(descriptor => descriptor.LinkTarget?.StartsWith("pipe:", StringComparison.Ordinal) is true);

    private static int[] PipesOfTheirOwn(IEnumerable<string> handed)
        =>
        [
            .. handed
                .Where(argument => argument.StartsWith("pipe:", StringComparison.Ordinal) && argument != "pipe:0" && argument != "pipe:1")
                .Select(argument => int.Parse(argument["pipe:".Length..], CultureInfo.InvariantCulture)),
        ];

    private static async Task WaitFor(string pids, int howMany)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (File.Exists(pids) && Read(pids).Count() >= howMany)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"the stand-in never wrote {howMany} process identifiers");
    }

    private static void KillAll(IEnumerable<int> pids)
    {
        foreach (int holder in pids)
        {
            try
            {
                Process.GetProcessById(holder).Kill();
            }
            catch (ArgumentException)
            {
            }
        }
    }

    private static IEnumerable<int> Read(string pids)
    {
        try
        {
            return
            [
                .. File.ReadAllLines(pids)
                    .Where(line => line.Length > 0)
                    .Select(line => int.Parse(line, CultureInfo.InvariantCulture)),
            ];
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static async Task WriteAndClose(ILiveTranscoder running, byte[] sent)
    {
        await running.Input.WriteAsync(sent);
        await running.Input.FlushAsync();
        await running.Input.DisposeAsync();
    }

    private static async Task<byte[]> ReadAll(Stream reading)
    {
        using var held = new MemoryStream();

        await reading.CopyToAsync(held);

        return held.ToArray();
    }

    private async Task<ILiveTranscoder> Started(
        string programme,
        LiveEncoder encoder,
        CancellationToken cancellationToken = default,
        TimeSpan? grace = null,
        CaptionOutlet captions = CaptionOutlet.None,
        StreamAttributes? attributes = null,
        SoundPlacement? sound = null,
        TimeProvider? clock = null)
    {
        LiveTranscoderStart start = await Starting(programme, encoder, cancellationToken, grace, captions, attributes, sound, clock);

        Assert.True(start.Running, start.Note);

        return start.Transcoder!;
    }

    private Task<LiveTranscoderStart> Starting(
        string programme,
        LiveEncoder encoder,
        CancellationToken cancellationToken = default,
        TimeSpan? grace = null,
        CaptionOutlet captions = CaptionOutlet.None,
        StreamAttributes? attributes = null,
        SoundPlacement? sound = null,
        TimeProvider? clock = null,
        VideoCodec format = VideoCodec.H264,
        IReadOnlyList<VideoCodec>? offered = null,
        LiveProbe probe = LiveProbe.Brief)
    {
        var settings = new LiveTranscodeSettings
        {
            Programme = programme,
            StopGrace = grace ?? TimeSpan.FromSeconds(2),
        };

        var factory = new LiveTranscoderFactory(
            settings,
            budget,
            new AlreadyChosen(encoder, offered ?? [VideoCodec.H264]),
            Machine,
            clock ?? TimeProvider.System);

        return factory.StartAsync(
            Service,
            LiveProfile.Hd30,
            format,
            sound ?? SoundPlacement.WholeStream(0),
            attributes ?? Interlaced,
            captions,
            probe,
            cancellationToken);
    }

    private sealed class AlreadyChosen(LiveEncoder encoder, IReadOnlyList<VideoCodec> offered) : ILiveEncoderSelector
    {
        public Task<LiveEncoderChoice> ChooseAsync(CancellationToken cancellationToken)
            => Task.FromResult(LiveEncoderChoice.Asked(encoder));

        public Task<IReadOnlyList<VideoCodec>> FormatsAsync(CancellationToken cancellationToken)
            => Task.FromResult(offered);
    }
}

using System.Runtime.Versioning;

using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
[SupportedOSPlatform("linux")]
public sealed class FfprobeSourceHeadTests : IDisposable
{
    private const string Source = "/srv/recordings/1872e6a880e94ac6a8f93f740239ef00.ts";

    private static readonly ServiceId Service = new(1064);

    private readonly StandIns standIns = new();

    public void Dispose() => standIns.Dispose();

    [Fact(DisplayName = "the head is asked for by key, on the programme's own video, over a little more than the longest skip, and read back by key")]
    public void TheHeadIsAskedForByKeyOnTheProgrammesOwnVideo()
    {
        string[] arguments = [.. FfprobeHeadInvocation.Arguments(Source, Service)];

        Assert.Equal("default=nw=1", arguments[arguments.IndexOf("-of") + 1]);
        Assert.Equal("p:1064:v:0", arguments[arguments.IndexOf("-select_streams") + 1]);
        Assert.Equal("format=start_time:frame=best_effort_timestamp_time", arguments[arguments.IndexOf("-show_entries") + 1]);
        Assert.Equal("%+6", arguments[arguments.IndexOf("-read_intervals") + 1]);
        Assert.Equal(FfprobeHeadInvocation.ReadInterval, arguments[arguments.IndexOf("-read_intervals") + 1]);
        Assert.Equal(FfprobeHeadInvocation.ReadFor.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture), FfprobeHeadInvocation.ReadInterval.TrimStart('%', '+'));
        Assert.Equal(FfmpegEncodeInvocation.VideoStream(Service), arguments[arguments.IndexOf("-select_streams") + 1]);
        Assert.Equal(Source, arguments[arguments.IndexOf("-i") + 1]);
        Assert.True(FfprobeHeadInvocation.ReadFor > EncodeTimeline.MostHeadSkip, "a first picture just beyond the longest skip is read, so it can be refused with its number");
    }

    [Fact(DisplayName = "the first picture ffprobe decoded, not the first packet, is the head — a source that begins at 30499.474078 with its first I frame at 30499.981278 is skipped by 0.5072")]
    public async Task TheFirstPictureDecodedIsTheHead()
    {
        SourceHeadReading reading = await Reading(standIns.Script(
            """
            printf 'best_effort_timestamp_time=30499.981278\n'
            printf 'best_effort_timestamp_time=30500.014644\n'
            printf 'best_effort_timestamp_time=30500.048011\n'
            printf 'start_time=30499.474078\n'
            """));

        Assert.True(reading.Measured, reading.Note);
        Assert.Equal(TimeSpan.FromSeconds(30499.474078), reading.Start);
        Assert.Equal(TimeSpan.FromSeconds(30499.981278), reading.FirstPicture);
        Assert.Equal(TimeSpan.FromSeconds(0.5072), reading.HeadSkip);
    }

    [Fact(DisplayName = "a source ffprobe reads as beginning before zero, because its clock comes around just after it begins, is read with its start below zero")]
    public async Task ASourceReadAsBeginningBeforeZeroIsReadBelowZero()
    {
        SourceHeadReading reading = await Reading(standIns.Script(
            """
            printf 'best_effort_timestamp_time=-3.092800\n'
            printf 'start_time=-3.600000\n'
            """));

        Assert.True(reading.Measured, reading.Note);
        Assert.Equal(TimeSpan.FromSeconds(-3.6), reading.Start);
        Assert.Equal(TimeSpan.FromSeconds(0.5072), reading.HeadSkip);
    }

    [Theory(DisplayName = "a start a whole turn of the clock or more before zero is no start ffprobe reads, and is said nothing about rather than taken")]
    [InlineData("-95443.717689", false)]
    [InlineData("-95444", false)]
    [InlineData("-95443.7", true)]
    public async Task AStartAWholeTurnOfTheClockBeforeZeroIsSaidNothingAbout(string start, bool taken)
    {
        SourceHeadReading reading = await Reading(standIns.Script(
            $"""
            printf 'best_effort_timestamp_time=-95443.5\n'
            printf 'start_time={start}\n'
            """));

        Assert.Equal(taken, reading.Measured);
        Assert.Equal(taken ? null : SourceHeadFault.SaidNothing, reading.Fault);
    }

    [Fact(DisplayName = "a picture whose timestamp ffprobe could not work out is passed over for the next, and what it complained about while exiting 0 decides nothing")]
    public async Task APictureWithoutATimestampIsPassedOverAndComplaintsDecideNothing()
    {
        SourceHeadReading reading = await Reading(standIns.Script(
            """
            printf '[mpeg2video @ 0x1] Invalid frame dimensions 0x0.\n' >&2
            printf 'best_effort_timestamp_time=N/A\n'
            printf 'best_effort_timestamp_time=30499.981278\n'
            printf 'start_time=30499.474078\n'
            """));

        Assert.True(reading.Measured, reading.Note);
        Assert.Equal(TimeSpan.FromSeconds(0.5072), reading.HeadSkip);
    }

    [Fact(DisplayName = "a head with no picture in reach, or no start, is said nothing about rather than skipped by nothing")]
    public async Task AHeadWithNoPictureOrNoStartIsSaidNothingAbout()
    {
        SourceHeadReading noPicture = await Reading(standIns.Script("printf 'start_time=30499.474078\\n'"));
        SourceHeadReading noStart = await Reading(standIns.Script("printf 'best_effort_timestamp_time=30499.981278\\n'"));
        SourceHeadReading backwards = await Reading(standIns.Script("printf 'best_effort_timestamp_time=30499.1\\nstart_time=30499.474078\\n'"));

        Assert.Equal(SourceHeadFault.SaidNothing, noPicture.Fault);
        Assert.Contains("decoded no picture in the first 6 s", noPicture.Note, StringComparison.Ordinal);
        Assert.Equal(SourceHeadFault.SaidNothing, noStart.Fault);
        Assert.Equal(SourceHeadFault.SaidNothing, backwards.Fault);
        Assert.Null(noPicture.HeadSkip);
    }

    [Theory(DisplayName = "BR-ED2-006: a head behind a broken packet is read without the packets that arrived broken, however near that packet a picture lies")]
    [InlineData("43001.4")]
    [InlineData("41000.35")]
    public async Task AHeadBehindABrokenPacketIsReadOffWhatArrivedWhole(string pictureOfAll)
    {
        SourceHeadReading reading = await Reading(HeadedByAStray(whole: "43000.75", pictureOfAll));

        Assert.True(reading.Measured, reading.Note);
        Assert.Equal(TimeSpan.FromSeconds(43000.75), reading.Start);
        Assert.Equal(TimeSpan.FromSeconds(0.65), reading.HeadSkip);
        Assert.Equal(TimeSpan.FromSeconds(2000.5), reading.PassedOver);
        Assert.Equal([0], reading.SoundsCarried);
    }

    [Theory(DisplayName = "BR-ED2-006: a head that lies too far in stays there when no broken packet is to blame")]
    [InlineData("41000.25")]
    [InlineData("N/A")]
    public async Task AHeadTooFarInWithNoStrayToBlameStaysWhereItIs(string whole)
    {
        SourceHeadReading reading = await Reading(HeadedByAStray(whole, pictureOfAll: "43001.4"));

        Assert.Equal(TimeSpan.FromSeconds(41000.25), reading.Start);
        Assert.False(EncodeTimeline.WithinReach(reading.HeadSkip!.Value));
        Assert.Equal(TimeSpan.Zero, reading.PassedOver);
    }

    private string HeadedByAStray(string whole, string pictureOfAll)
        => standIns.Script(
            $"""
            case "$*" in
                *channels*) printf 'index=2\nchannels=2\n' ;;
                *frame=*discardcorrupt*) printf 'best_effort_timestamp_time=43001.4\nstart_time={whole}\n' ;;
                *discardcorrupt*) printf 'start_time={whole}\n' ;;
                *frame=*) printf 'best_effort_timestamp_time={pictureOfAll}\nstart_time=41000.25\n' ;;
                *) printf 'start_time=41000.25\n' ;;
            esac
            """);

    [Fact]
    public async Task AProgrammeThatRefusedSaysWithWhatCode()
    {
        SourceHeadReading reading = await Reading(standIns.Script("printf 'no such file\\n' >&2; exit 1"));

        Assert.Equal(SourceHeadFault.Refused, reading.Fault);
        Assert.Equal(1, reading.ExitCode);
        Assert.Contains("no such file", reading.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProbeThatIsNotOnThisMachineOrWillNotStopIsAFaultNotAnException()
    {
        SourceHeadReading missing = await Reading(standIns.Named("no-such-programme"));
        SourceHeadReading slow = await Reading(standIns.Script("sleep 60"), TimeSpan.FromMilliseconds(250));

        Assert.Equal(SourceHeadFault.ProgrammeMissing, missing.Fault);
        Assert.NotEmpty(missing.Note);
        Assert.DoesNotContain('/', missing.Note);
        Assert.Equal(SourceHeadFault.TimedOut, slow.Fault);
    }

    [Fact(DisplayName = "a prober that read the head and then refused to say which sounds the source carries leaves the head read, names no sound, and says with what code and what it complained of")]
    public async Task AProberThatRefusedTheSoundsLeavesTheHeadReadAndSaysWhy()
    {
        SourceHeadReading reading = await Reading(standIns.Script(
            """
            case " $* " in
              *" p:1064:a "*) printf 'the sounds could not be told apart\n' >&2; exit 3 ;;
            esac
            printf 'best_effort_timestamp_time=30499.981278\n'
            printf 'start_time=30499.474078\n'
            """));

        Assert.True(reading.Measured, reading.Note);
        Assert.Empty(reading.SoundsCarried);
        Assert.Contains("exited 3", reading.SoundsUnread, StringComparison.Ordinal);
        Assert.Contains("the sounds could not be told apart", reading.SoundsUnread, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a prober that names the sounds leaves nothing to say about them going unread")]
    public async Task AProberThatNamesTheSoundsSaysNothingWentUnread()
    {
        SourceHeadReading reading = await Reading(standIns.Script(
            """
            case " $* " in
              *" p:1064:a "*) printf 'index=2\nchannels=2\n'; exit 0 ;;
            esac
            printf 'best_effort_timestamp_time=30499.981278\n'
            printf 'start_time=30499.474078\n'
            """));

        Assert.Equal([0], reading.SoundsCarried);
        Assert.Null(reading.SoundsUnread);
    }

    private Task<SourceHeadReading> Reading(string prober, TimeSpan? longest = null)
        => new FfprobeSourceHead(
                new MachineSettings { Prober = prober, LongestRead = longest ?? TimeSpan.FromSeconds(30) },
                TimeProvider.System)
            .ReadAsync(Source, Service, CancellationToken.None);

    [Fact(DisplayName = "the sounds are asked for on the programme's own sounds, by their index and channels, each counted once though ffprobe names it under the programme and again on its own, and a sound that ffprobe read no channels for is left out")]
    public void TheSoundsAreAskedForOnTheProgrammesOwnSoundsAndOneWithNoChannelsIsLeftOut()
    {
        string[] arguments = [.. FfprobeHeadInvocation.Sounds(Source, Service)];

        Assert.Equal("default=nw=1", arguments[arguments.IndexOf("-of") + 1]);
        Assert.Equal("p:1064:a", arguments[arguments.IndexOf("-select_streams") + 1]);
        Assert.Equal("stream=index,channels", arguments[arguments.IndexOf("-show_entries") + 1]);
        Assert.DoesNotContain("-read_intervals", arguments);
        Assert.Equal(FfmpegEncodeInvocation.ProbeBytes, arguments[arguments.IndexOf("-probesize") + 1]);
        Assert.Equal(FfmpegEncodeInvocation.ProbeMicroseconds, arguments[arguments.IndexOf("-analyzeduration") + 1]);
        Assert.True(arguments.IndexOf("-analyzeduration") < arguments.IndexOf("-i"));
        Assert.Equal(Source, arguments[arguments.IndexOf("-i") + 1]);
        Assert.Equal(
            [0, 2],
            FfprobeSourceHead.SoundsCarried(Carina.Infrastructure.Machines.FfprobeRecords.From(
                "index=2\nchannels=2\nindex=22\nchannels=0\nindex=23\nchannels=2\nindex=24\nchannels=N/A\nindex=2\nchannels=2\nindex=22\nchannels=0\nindex=23\nchannels=2\nindex=24\nchannels=N/A\n")));
    }
}

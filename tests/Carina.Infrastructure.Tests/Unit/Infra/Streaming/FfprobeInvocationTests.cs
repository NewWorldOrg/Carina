using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[Trait("Category", "Unit")]
public sealed class FfprobeInvocationTests
{
    [Fact]
    public void TheAnswerIsAskedForByKeyRatherThanByPlace()
    {
        List<string> arguments = [.. FfprobeInvocation.Arguments(new StreamSource("/srv/recordings/k-1.ts"))];

        Assert.Equal("default=nw=1", arguments[arguments.IndexOf("-of") + 1]);
    }

    [Fact]
    public void EveryAttributeTheReaderNeedsIsAskedFor()
    {
        Assert.All(
            new[] { "codec_type", "width", "height", "field_order", "r_frame_rate", "channels", "channel_layout" },
            entry => Assert.Contains(entry, FfprobeInvocation.Entries, StringComparison.Ordinal));
    }

    [Fact]
    public void BrPd016WhereTheFilesClockBeginsIsAskedForByKeyAndNothingElseIs()
    {
        List<string> arguments = [.. FfprobeInvocation.Start(new StreamSource("/srv/recordings/k-1.ts"))];

        Assert.Equal("default=nw=1", arguments[arguments.IndexOf("-of") + 1]);
        Assert.Equal("format=start_time", arguments[arguments.IndexOf("-show_entries") + 1]);
        Assert.DoesNotContain("-select_streams", arguments);
        Assert.Equal(["-i", "/srv/recordings/k-1.ts"], arguments[^2..]);
    }

    [Fact(DisplayName = "BR-ED2-006: where the packets that arrived whole begin is asked for as the file's start is, with the broken ones thrown away before the input is read")]
    public void WhereWhatArrivedWholeBeginsIsAskedForWithTheBrokenPacketsThrownAway()
    {
        StreamSource source = new("/srv/recordings/k-1.ts");
        List<string> arguments = [.. FfprobeInvocation.StartOfWhatArrivedWhole(source)];

        Assert.Equal("discardcorrupt", arguments[arguments.IndexOf("-fflags") + 1]);
        Assert.True(arguments.IndexOf("-fflags") < arguments.IndexOf("-i"));
        Assert.Equal(FfprobeInvocation.Start(source), [.. arguments.Where(argument => argument is not ("-fflags" or "discardcorrupt"))]);
    }

    [Fact]
    public void TheProgrammesAreAskedForAsJsonSoThatEachOnesStreamsStayWithIt()
    {
        List<string> arguments = [.. FfprobeInvocation.Programmes(new StreamSource("/srv/recordings/k-1.ts"))];

        Assert.Equal("json", arguments[arguments.IndexOf("-of") + 1]);
        Assert.Contains("-show_programs", arguments);
        Assert.Equal("program=program_id:stream=codec_type", arguments[arguments.IndexOf("-show_entries") + 1]);
        Assert.Equal("/srv/recordings/k-1.ts", arguments[^1]);
        Assert.Equal("-i", arguments[^2]);
    }

    [Fact]
    public void AskingWhichProgrammeCarriesWhatFillsNothingInButTheSource()
    {
        string[] one = [.. FfprobeInvocation.Programmes(new StreamSource("/srv/recordings/k-1.ts"))];
        string[] other = [.. FfprobeInvocation.Programmes(new StreamSource("/srv/recordings/k-2.ts"))];

        Assert.Equal(one[..^1], other[..^1]);
    }

    [Fact]
    public void TheSourceIsTheLastArgumentAndFollowsTheOneThatNamesAnInput()
    {
        string[] arguments = [.. FfprobeInvocation.Arguments(new StreamSource("/srv/recordings/k-1.ts"))];

        Assert.Equal("/srv/recordings/k-1.ts", arguments[^1]);
        Assert.Equal("-i", arguments[^2]);
    }

    [Fact]
    public void NothingButTheSourceVaries()
    {
        string[] one = [.. FfprobeInvocation.Arguments(new StreamSource("/srv/recordings/k-1.ts"))];
        string[] other = [.. FfprobeInvocation.Arguments(new StreamSource("/srv/recordings/k-2.ts"))];

        Assert.Equal(one[..^1], other[..^1]);
    }

    [Theory]
    [InlineData("-i")]
    [InlineData("-f")]
    [InlineData("--help")]
    public void ASourceThatWouldBeReadAsAnOptionIsRefused(string value)
    {
        Assert.Throws<ArgumentException>(() => new StreamSource(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ASourceThatNamesNothingIsRefused(string value)
    {
        Assert.Throws<ArgumentException>(() => new StreamSource(value));
    }

    [Fact]
    public void ASourceCarryingTextFromTheBroadcastIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new StreamSource("/srv/recordings/one\ntwo.ts"));
    }

    [Fact]
    public void APathThatMerelyLooksLikeProgrammeTextIsStillOneArgument()
    {
        string[] arguments = [.. FfprobeInvocation.Arguments(
            new StreamSource("/srv/recordings/k-1 ; rm -rf / ; .ts"))];

        Assert.Equal("/srv/recordings/k-1 ; rm -rf / ; .ts", arguments[^1]);
        Assert.Equal(9, arguments.Length);
    }
}

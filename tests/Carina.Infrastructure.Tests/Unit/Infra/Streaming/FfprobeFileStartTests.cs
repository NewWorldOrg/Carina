using System.Runtime.Versioning;

using Carina.Domain.Machines;
using Carina.Infrastructure.Machines;
using Carina.Infrastructure.Streaming;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[Trait("Category", "Unit")]
[SupportedOSPlatform("linux")]
public sealed class FfprobeFileStartTests : IDisposable
{
    private const string Source = "/srv/recordings/k-1.ts";

    private readonly StandIns standIns = new();

    public void Dispose() => standIns.Dispose();

    [Fact(DisplayName = "where the file's clock begins is read by its key, hours into the day or before zero")]
    public void WhereTheFilesClockBeginsIsReadByItsKey()
    {
        Assert.Equal(TimeSpan.FromSeconds(51234.567891), FfprobeFileStart.Of(Said(0, "start_time=51234.567891\n")));
        Assert.Equal(TimeSpan.FromSeconds(-2.6), FfprobeFileStart.Of(Said(0, "duration=10.0\nstart_time=-2.600000\n")));
    }

    [Fact(DisplayName = "an answer without the key, with no number under it, or from a run that failed says nothing")]
    public void AnAnswerWithoutANumberSaysNothing()
    {
        Assert.Null(FfprobeFileStart.Of(Said(0, string.Empty)));
        Assert.Null(FfprobeFileStart.Of(Said(0, "start_time=N/A\n")));
        Assert.Null(FfprobeFileStart.Of(Said(1, "start_time=1.000000\n")));
        Assert.Null(FfprobeFileStart.Of(new ProgrammeSaid(null, ProgrammeFault.TimedOut, "start_time=1.000000\n", string.Empty)));
    }

    [Fact(DisplayName = "BR-ED2-006: a clock that only a packet which arrived broken tells, far ahead of every other, is passed over, and how far ahead it stood is said")]
    public async Task AClockOnlyABrokenPacketTellsIsPassedOver()
    {
        FileStartReading reading = await ReadAsync(Telling(all: "41000.25", whole: "43000.75"));

        Assert.Equal(TimeSpan.FromSeconds(43000.75), reading.Start);
        Assert.Equal(TimeSpan.FromSeconds(2000.5), reading.PassedOver);
    }

    [Theory(DisplayName = "BR-ED2-006: the start read off every packet stands to the microsecond when the packets that arrived whole tell the same, one no more than ten seconds away, or none")]
    [InlineData("30000.040911")]
    [InlineData("30000.049911")]
    [InlineData("30010.040911")]
    [InlineData("20000.000000")]
    [InlineData("N/A")]
    public async Task TheStartReadOffEveryPacketStands(string whole)
    {
        FileStartReading reading = await ReadAsync(Telling(all: "30000.040911", whole));

        Assert.Equal(TimeSpan.FromSeconds(30000.040911), reading.Start);
        Assert.Equal(TimeSpan.Zero, reading.PassedOver);
    }

    [Fact(DisplayName = "BR-ED2-006: when the packets that arrived whole could not be asked about, the start goes unread with what the prober said, rather than kept unchecked")]
    public async Task AStartThatCouldNotBeCheckedGoesUnread()
    {
        FileStartReading reading = await ReadAsync(standIns.Script(
            """
            case "$*" in
                *discardcorrupt*) printf 'the disk went away\n' >&2; exit 1 ;;
                *) printf 'start_time=30000.040911\n' ;;
            esac
            """));

        Assert.Null(reading.Start);
        Assert.Equal(1, reading.Said.ExitCode);
        Assert.Contains("the disk went away", reading.Said.Complained, StringComparison.Ordinal);
    }

    private static ProgrammeSaid Said(int exitCode, string said) => new(exitCode, null, said, string.Empty);

    private string Telling(string all, string whole)
        => standIns.Script(
            $"""
            case "$*" in
                *discardcorrupt*) printf 'start_time={whole}\n' ;;
                *) printf 'start_time={all}\n' ;;
            esac
            """);

    private static Task<FileStartReading> ReadAsync(string prober)
        => FfprobeFileStart.ReadAsync(
            new MachineSettings { Prober = prober, LongestRead = TimeSpan.FromSeconds(30) },
            Source,
            TimeProvider.System,
            CancellationToken.None);
}

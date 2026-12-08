using Carina.Domain.Base;

namespace Carina.Domain.Tests.Unit.Base;

[Trait("Category", "Unit")]
public sealed class ProgrammeExitTests
{
    [Theory(DisplayName = "a code that a signal leaves behind names the signal, so the last words of the programme are not read as the reason")]
    [InlineData(137, "137, the code of a programme ended by signal 9 (SIGKILL)")]
    [InlineData(143, "143, the code of a programme ended by signal 15 (SIGTERM)")]
    [InlineData(139, "139, the code of a programme ended by signal 11 (SIGSEGV)")]
    [InlineData(141, "141, the code of a programme ended by signal 13 (SIGPIPE)")]
    [InlineData(134, "134, the code of a programme ended by signal 6 (SIGABRT)")]
    public void ACodeThatASignalLeavesBehindNamesTheSignal(int code, string expected)
    {
        Assert.Equal(expected, ProgrammeExit.Of(code));
        Assert.True(ProgrammeExit.Signalled(code));
    }

    [Theory(DisplayName = "any other code is told as it is, the codes ffmpeg makes of its own errors among them")]
    [InlineData(1)]
    [InlineData(187)]
    [InlineData(234)]
    [InlineData(255)]
    [InlineData(-1)]
    public void AnyOtherCodeIsToldAsItIs(int code)
    {
        Assert.Equal(code.ToString(System.Globalization.CultureInfo.InvariantCulture), ProgrammeExit.Of(code));
        Assert.False(ProgrammeExit.Signalled(code));
    }
}

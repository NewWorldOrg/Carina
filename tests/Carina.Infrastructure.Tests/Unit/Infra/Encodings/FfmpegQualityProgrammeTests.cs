using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Encodings;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class FfmpegQualityProgrammeTests : IDisposable
{
    private readonly string room = Directory.CreateTempSubdirectory("carina-quality-programme-").FullName;

    public void Dispose() => Directory.Delete(room, true);

    [Fact(DisplayName = "a version that could not be read is not remembered: the programme is asked again the next time, and what it then says is the version")]
    public async Task AVersionThatCouldNotBeReadIsNotRemembered()
    {
        string path = Path.Combine(room, "ffmpeg");
        var programme = new FfmpegQualityProgramme(new MachineSettings { Programme = path }, TimeProvider.System);

        string missing = await programme.VersionAsync(CancellationToken.None);
        StandInProgramme.Written(path, "exit 3");
        string refused = await programme.VersionAsync(CancellationToken.None);
        StandInProgramme.Written(path, "printf 'something else entirely\\n'");
        string unnamed = await programme.VersionAsync(CancellationToken.None);
        StandInProgramme.Written(path, "printf 'ffmpeg version 9.9-test Copyright\\n'");
        string read = await programme.VersionAsync(CancellationToken.None);

        Assert.Equal(EncodeQualityCase.VersionUnread, missing);
        Assert.Equal(EncodeQualityCase.VersionUnread, refused);
        Assert.Equal(EncodeQualityCase.VersionUnread, unnamed);
        Assert.Equal("9.9-test", read);
    }

    [Fact(DisplayName = "a version that was read is kept for as long as the process lives")]
    public async Task AVersionThatWasReadIsKept()
    {
        string path = StandInProgramme.Written(Path.Combine(room, "ffmpeg"), "printf 'ffmpeg version 9.9-test Copyright\\n'");
        var programme = new FfmpegQualityProgramme(new MachineSettings { Programme = path }, TimeProvider.System);

        string first = await programme.VersionAsync(CancellationToken.None);
        StandInProgramme.Written(path, "exit 3");
        string second = await programme.VersionAsync(CancellationToken.None);

        Assert.Equal("9.9-test", first);
        Assert.Equal("9.9-test", second);
    }
}

using System.Runtime.Versioning;

using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Infrastructure.Machines;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[SupportedOSPlatform("linux")]
[Trait("Category", "Material")]
public sealed class FfmpegSponsorLettersReaderMaterialTests : IDisposable
{
    private const int SecondsOfEach = 5;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly MachineSettings Machine = new();

    private static readonly ServiceId Service = new(1040);

    private readonly string room = Directory.CreateTempSubdirectory("carina-letters-").FullName;

    private readonly LowestPriorityScheduler lowest = new();

    public void Dispose()
    {
        lowest.Dispose();
        Directory.Delete(room, recursive: true);
    }

    [Fact(DisplayName = "BR-CD-037: the letters are read from the stretch of a broadcast that shows them, though its pictures are narrower than they are seen, and not from the stretch after it")]
    public async Task TheLettersAreReadFromTheStretchThatShowsThem()
    {
        string source = await BroadcastAsync();
        FfmpegSponsorLettersReader reader = new(Machine, SponsorLettersSettings.Default, lowest, TimeProvider.System);

        Assert.Equal(SponsorLettersRead.Read(true), await reader.ReadAsync(new PicturesToRead(source, Service, Seconds(0.3), Seconds(SecondsOfEach - 0.3)), Cancel));
        Assert.Equal(SponsorLettersRead.Read(false), await reader.ReadAsync(new PicturesToRead(source, Service, Seconds(SecondsOfEach + 0.3), Seconds((SecondsOfEach * 2) - 0.3)), Cancel));
        Assert.Null((await reader.ReadAsync(new PicturesToRead(source, new ServiceId(1041), Seconds(0.3), Seconds(4)), Cancel)).AreShown);
    }

    private async Task<string> BroadcastAsync()
    {
        string pictures = Path.Combine(room, "pictures.grey");
        string source = Path.Combine(room, "broadcast.m2ts");

        await using (FileStream written = File.Create(pictures))
        {
            for (int second = 0; second < SecondsOfEach * 2; second++)
            {
                PaintedPicture picture = PaintedPicture.Busy(second);

                await written.WriteAsync(second < SecondsOfEach ? picture.Write("提供", 850, 220, 84).Bytes() : picture.Bytes());
            }
        }

        ProgrammeSaid said = await AnotherProgramme.SayAsync(
            Machine.Programme,
            [
                "-nostdin", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "gray", "-s", "1920x1080", "-r", "1", "-i", pictures,
                "-vf", "fps=30000/1001,scale=1440:1080,setsar=4/3,format=yuv420p", "-c:v", "mpeg2video", "-b:v", "15M", "-g", "15",
                "-map", "0:v:0", "-program", "program_num=1040:st=0", "-f", "mpegts", source,
            ],
            ProgrammePriority.Yielding,
            TimeSpan.FromMinutes(3),
            TimeProvider.System,
            Cancel);

        Assert.True(said is { Fault: null, ExitCode: 0 }, said.Complained);

        return source;
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}

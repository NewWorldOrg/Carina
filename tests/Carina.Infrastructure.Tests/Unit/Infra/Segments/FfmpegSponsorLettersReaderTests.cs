using System.Runtime.Versioning;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Programmes;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[SupportedOSPlatform("linux")]
[Trait("Category", "Unit")]
public sealed class FfmpegSponsorLettersReaderTests : IDisposable
{
    private const string LastArgument = "for last; do :; done";

    private static readonly PicturesToRead Asked = new("/srv/a recording.m2ts", new ServiceId(1040), TimeSpan.FromSeconds(100.3), TimeSpan.FromSeconds(114.7));

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly StandIns stands = new();

    private readonly LowestPriorityScheduler lowest = new();

    public void Dispose()
    {
        lowest.Dispose();
        stands.Dispose();
    }

    [Fact(DisplayName = "BR-CD-037: at most six whole pictures of the programme are taken from the place, spread over it, grey and as large as the letters are read")]
    public void TheCommandIsTheOneTried()
        => Assert.Equal(
            [
                "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-threads", "1", "-filter_threads", "1", "-fflags", "discardcorrupt",
                "-skip_frame", "nokey", "-copyts", "-ss", "100.3", "-t", "14.4", "-i", "/srv/a recording.m2ts", "-map", "0:p:1040:v:0",
                "-vf", "select=isnan(prev_selected_t)+gte(t-prev_selected_t\\,2.4),scale=1920:1080,format=gray",
                "-frames:v", "6", "-fps_mode", "passthrough", "-c:v", "rawvideo", "-f", "rawvideo", "/room/pictures.grey",
            ],
            FfmpegPicturesInvocation.Arguments(Asked, "/room/pictures.grey"));

    [Fact(DisplayName = "BR-CD-037: the pictures are taken 0.3 seconds inside either end, so that those beside the place stay out")]
    public void ThePicturesAreTakenInside()
    {
        DateTime began = new(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc);
        ProgrammeCopy copy = new(new NetworkId(1), new ServiceId(1040), began, null, began, "架空の物語", [], [], null, AudioMode.Stereo, null);

        Assert.Equal(Asked with { Source = "/srv/a" }, PicturesToRead.Of("/srv/a", copy, new PlaceToSee(TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(115))));
    }

    [Theory(DisplayName = "BR-CD-037: the letters are read from the pictures taken, at the lowest priority, and nothing is left behind")]
    [InlineData("提供", true)]
    [InlineData("編集", false)]
    public async Task TheLettersAreRead(string text, bool shown)
    {
        string nice = stands.Named("nice");
        string room = stands.Named("room");
        string pictures = await PicturesAsync(PaintedPicture.Busy(1).Write(text, 850, 220, 84), PaintedPicture.Busy(2).Write(text, 850, 220, 84));

        SponsorLettersRead read = await Reader($"{LastArgument}\nnice > {nice}\ndirname \"$last\" > {room}\ncp {pictures} \"$last\"").ReadAsync(Asked, Cancel);

        Assert.Equal((shown, null), (read.AreShown, read.Fault));
        Assert.Equal("19", (await File.ReadAllTextAsync(nice)).Trim());
        Assert.False(Directory.Exists((await File.ReadAllTextAsync(room)).Trim()));
    }

    [Theory(DisplayName = "BR-CD-037: a program that fails, writes nothing, or writes no whole picture is told as what failed")]
    [InlineData("echo 'no such stream' >&2; exit 3", "no such stream")]
    [InlineData("exit 0", "wrote nothing")]
    [InlineData(LastArgument + "\n: > \"$last\"", "wrote 0 bytes")]
    [InlineData(LastArgument + "\nprintf 'half' > \"$last\"", "wrote 4 bytes")]
    public async Task WhatFailsIsTold(string taking, string complaint)
    {
        SponsorLettersRead read = await Reader(taking).ReadAsync(Asked, Cancel);

        Assert.Null(read.AreShown);
        Assert.StartsWith("ffmpeg", read.Fault, StringComparison.Ordinal);
        Assert.Contains(complaint, read.Fault, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-037: a program or a reading that takes too long is given up and told")]
    public async Task WhatTakesTooLongIsGivenUp()
    {
        string pictures = await PicturesAsync(PaintedPicture.Busy(1), PaintedPicture.Busy(2));
        SponsorLettersSettings settings = new() { LongestTaking = TimeSpan.FromMilliseconds(200) };

        Assert.StartsWith("ffmpeg did not run to its end", (await Reader("exec sleep 600", settings).ReadAsync(Asked, Cancel)).Fault, StringComparison.Ordinal);

        settings = new SponsorLettersSettings { LongestReading = TimeSpan.FromMilliseconds(1) };

        Assert.StartsWith("the letters were still being read", (await Reader($"{LastArgument}\ncp {pictures} \"$last\"", settings).ReadAsync(Asked, Cancel)).Fault, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-037: a look given up kills the program and leaves nothing behind")]
    public async Task ALookGivenUpKillsTheProgram()
    {
        string pids = stands.Named("pids");
        string room = stands.Named("room");
        using CancellationTokenSource stopping = new();
        Task<SponsorLettersRead> reading = Reader($"{LastArgument}\ndirname \"$last\" > {room}\necho $$ >> {pids}\nexec sleep 600").ReadAsync(Asked, stopping.Token);
        await StandIns.WroteDown(pids, 1);

        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.True(await stands.NothingIsLeftOf(StandIns.Pids(pids)));
        Assert.False(Directory.Exists((await File.ReadAllTextAsync(room)).Trim()));
    }

    private async Task<string> PicturesAsync(params PaintedPicture[] pictures)
    {
        string written = stands.Named("pictures.grey");
        await File.WriteAllBytesAsync(written, [.. pictures.SelectMany(picture => picture.Bytes())]);

        return written;
    }

    private FfmpegSponsorLettersReader Reader(string taking, SponsorLettersSettings? settings = null)
        => new(new MachineSettings { Programme = stands.Script(taking) }, settings ?? SponsorLettersSettings.Default, lowest, TimeProvider.System);
}

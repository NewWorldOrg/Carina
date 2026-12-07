using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.Infrastructure.Thumbnails;
using Carina.TestSupport;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Thumbnails;

[Trait("Category", "Unit")]
public sealed class DrawnThumbnailsTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Noon = new(2026, 8, 26, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempTree shelf = new();

    private readonly HeldRecordings recordings = new();

    private readonly TroublesToldLately lately = new(TimeProvider.System);

    private readonly HeardOf<DrawnThumbnails> heard = new();

    public void Dispose() => shelf.Dispose();

    [Fact(DisplayName = "a picture that was drawn is read off the shelf, and nothing is said")]
    public async Task APictureThatWasDrawnIsRead()
    {
        Recording recording = Illustrated();
        File.WriteAllBytes(PathOf(recording), [0xff, 0xd8, 0xff]);

        DrawnThumbnail drawn = await Thumbnails().OfAsync(recording.Id, Cancel);

        Assert.Null(drawn.Refusal);
        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "a picture the ledger says was drawn and the shelf does not hold is out of reach, and nothing is said, since a file that is gone is an ending this expects")]
    public async Task APictureThatIsGoneSaysNothing()
    {
        Recording recording = Illustrated();

        DrawnThumbnail drawn = await Thumbnails().OfAsync(recording.Id, Cancel);

        Assert.Equal(DrawnThumbnailRefusal.PictureOutOfReach, drawn.Refusal);
        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "a picture that is there and cannot be read is out of reach and warned about once with the recording and what the disk refused, only at debug while it goes on, and afresh once it was read in between")]
    public async Task APictureThatCannotBeReadIsWarnedAboutOnce()
    {
        Recording recording = Illustrated();
        Directory.CreateDirectory(PathOf(recording));

        DrawnThumbnail drawn = await Thumbnails().OfAsync(recording.Id, Cancel);
        await Thumbnails().OfAsync(recording.Id, Cancel);

        Assert.Equal(DrawnThumbnailRefusal.PictureOutOfReach, drawn.Refusal);
        Assert.Equal([LogLevel.Warning, LogLevel.Debug], heard.Lines.Select(line => line.Level));
        HeardLine warned = heard.Lines[0];
        Assert.True(warned.Thrown is IOException or UnauthorizedAccessException, $"{warned.Thrown}");
        Assert.Equal(recording.Id.Wire, warned.Value("Recording"));

        Directory.Delete(PathOf(recording));
        File.WriteAllBytes(PathOf(recording), [0xff, 0xd8, 0xff]);
        await Thumbnails().OfAsync(recording.Id, Cancel);
        File.Delete(PathOf(recording));
        Directory.CreateDirectory(PathOf(recording));
        await Thumbnails().OfAsync(recording.Id, Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Warning], heard.Lines.Select(line => line.Level));
    }

    [Fact(DisplayName = "a picture that goes on being unreadable for another reason is warned about again, with what the disk refused that time")]
    public async Task APictureThatCannotBeReadForAnotherReasonIsWarnedAboutAgain()
    {
        Recording recording = Illustrated();
        File.CreateSymbolicLink(PathOf(recording), PathOf(recording));

        await Thumbnails().OfAsync(recording.Id, Cancel);
        File.Delete(PathOf(recording));
        Directory.CreateDirectory(PathOf(recording));
        await Thumbnails().OfAsync(recording.Id, Cancel);
        await Thumbnails().OfAsync(recording.Id, Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Warning, LogLevel.Debug], heard.Lines.Select(line => line.Level));
        Assert.NotEqual(heard.Lines[0].Thrown!.GetType(), heard.Lines[1].Thrown!.GetType());
    }

    private DrawnThumbnails Thumbnails()
        => new(recordings, new ThumbnailSettings { WrittenTo = shelf.Root }, lately, heard);

    private string PathOf(Recording recording) => Path.Combine(shelf.Root, recording.Id.Wire + ThumbnailJob.Extension);

    private Recording Illustrated()
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32737), new ServiceId(1024), new EventId(4098), Noon),
            new OutputRoot("bulk"),
            RecordingFileName.For(id, ".m2ts"),
            Noon,
            Noon.AddHours(1),
            new ProgrammeSnapshot(
                "A programme",
                "What it is about",
                string.Empty,
                [],
                Noon,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            Noon);
        recording.Wrote(TimeSpan.FromMinutes(30));
        recording.Abort(Noon.AddMinutes(30));
        recording.Settle(RecordingOutcome.Complete, 1_000, Noon.AddMinutes(30));
        recording.Illustrate(ThumbnailState.Ready);
        recordings.Recordings.Add(recording);

        return recording;
    }
}

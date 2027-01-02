using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Integrity;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.Infrastructure.Thumbnails;
using Carina.TestSupport;

using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Thumbnails;

[Trait("Category", "Unit")]
public sealed class ScrubberTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime Noon = new(2026, 8, 26, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly byte[] Picture = [0xff, 0xd8, 0xff];

    [Fact]
    public async Task AFrameIsTakenFromTheRecordedServiceAtThePositionAskedFor()
    {
        var renderer = new HeldRenderer();
        Recording recording = Ended(new ServiceId(23610));

        ScrubFrame frame = await Scrubber(renderer, recording)
            .AtAsync(recording.Id, TimeSpan.FromSeconds(412.5), Cancel);

        ThumbnailFrameRequest asked = Assert.Single(renderer.AskedForAFrame);

        Assert.Equal(23610, asked.Service.Value);
        Assert.Equal(TimeSpan.FromSeconds(412.5), asked.At);
        Assert.Equal("/mounted/bulk/" + recording.FileName.Value, asked.Source);
        Assert.Null(frame.Refusal);
    }

    [Fact]
    public async Task BrKd027AFrameAskedForNearASeamIsTakenPastIt()
    {
        HeldRenderer renderer = new();
        Recording recording = Begin(new ServiceId(1024));
        recording.Missed(new RecordingGap(Noon.AddSeconds(312), Noon.AddSeconds(314.5)));
        recording.Wrote(TimeSpan.FromMinutes(30));
        recording.Abort(Noon.AddMinutes(30));
        recording.Settle(RecordingOutcome.Complete, 1_000, Noon.AddMinutes(30));

        await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(313), Cancel);
        await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(400), Cancel);

        Assert.Equal(
            [TimeSpan.FromSeconds(317.5), TimeSpan.FromSeconds(400)],
            renderer.AskedForAFrame.Select(asked => asked.At));
    }

    [Fact]
    public async Task ThePictureTheProgrammeHandedOverIsThePictureThatComesBack()
    {
        var renderer = new HeldRenderer(framed: _ => ThumbnailRender.Drawn(Picture));
        Recording recording = Ended(new ServiceId(1024));

        ScrubFrame frame = await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal(Picture, frame.Picture);
    }

    [Fact]
    public async Task ARecordingNobodyHasHeardOfIsSaidSoAndNothingIsRun()
    {
        var renderer = new HeldRenderer();

        ScrubFrame frame = await Scrubber(renderer).AtAsync(RecordingId.New(), TimeSpan.Zero, Cancel);

        Assert.Equal(ScrubRefusal.NoSuchRecording, frame.Refusal);
        Assert.Empty(renderer.AskedForAFrame);
    }

    [Fact]
    public async Task ARecordingStillBeingWrittenHasNoFrameHandedOutOfIt()
    {
        var renderer = new HeldRenderer();
        Recording recording = Begin(new ServiceId(1024));

        ScrubFrame frame = await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal(ScrubRefusal.StillBeingWritten, frame.Refusal);
        Assert.Empty(renderer.AskedForAFrame);
    }

    [Fact]
    public async Task ARootThisProcessCannotFindIsToldApartFromAPositionThatHoldsNoFrame()
    {
        var renderer = new HeldRenderer();
        Recording recording = Ended(new ServiceId(1024), new OutputRoot("elsewhere"));

        ScrubFrame frame = await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal(ScrubRefusal.SourceOutOfReach, frame.Refusal);
        Assert.Empty(renderer.AskedForAFrame);
    }

    [Fact]
    public async Task APositionPastTheEndIsAnsweredWithNoFrameRatherThanAFrameFromSomewhereElse()
    {
        var renderer = new HeldRenderer(
            framed: _ => ThumbnailRender.Failed(ThumbnailFault.NothingWasWritten, "nothing there"));
        Recording recording = Ended(new ServiceId(1024));

        ScrubFrame frame = await Scrubber(renderer, recording)
            .AtAsync(recording.Id, TimeSpan.FromHours(9), Cancel);

        Assert.Equal(ScrubRefusal.NothingWasDrawn, frame.Refusal);
        Assert.Equal(TimeSpan.FromHours(9), Assert.Single(renderer.AskedForAFrame).At);
    }

    [Fact]
    public async Task AFileTheLedgerNamesAndTheDiskDoesNotIsAnOutOfReachSource()
    {
        var renderer = new HeldRenderer(
            framed: _ => ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "gone"));
        Recording recording = Ended(new ServiceId(1024));

        ScrubFrame frame = await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal(ScrubRefusal.SourceOutOfReach, frame.Refusal);
    }

    [Theory]
    [InlineData(ThumbnailFault.ProgrammeMissing)]
    [InlineData(ThumbnailFault.Refused)]
    [InlineData(ThumbnailFault.TimedOut)]
    public async Task AProgrammeThatIsGoneOrRefusedOrHungLeavesTheCallerWithoutAFrame(ThumbnailFault fault)
    {
        var renderer = new HeldRenderer(
            framed: _ => fault is ThumbnailFault.Refused
                ? ThumbnailRender.Refused(234, "it complained")
                : ThumbnailRender.Failed(fault, "it did not answer"));
        Recording recording = Ended(new ServiceId(1024));

        ScrubFrame frame = await Scrubber(renderer, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal(ScrubRefusal.NothingWasDrawn, frame.Refusal);
    }

    [Fact(DisplayName = "a frame the programme refused to draw is warned about once with the recording, the position, the fault, the exit code and what it said, and only at debug while the same recording goes on giving none")]
    public async Task AFrameThatWasNotDrawnIsWarnedAboutOnceWhileItGoesOn()
    {
        var renderer = new HeldRenderer(framed: _ => ThumbnailRender.Refused(234, "it complained"));
        Recording recording = Ended(new ServiceId(1024));
        var lately = new TroublesToldLately(TimeProvider.System);
        var heard = new HeardOf<Scrubber>();

        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(10), Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(11), Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(12), Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Debug], heard.Lines.Select(line => line.Level));
        HeardLine first = heard.Lines[0];
        Assert.Equal(recording.Id.Wire, first.Value("Recording"));
        Assert.Equal(TimeSpan.FromSeconds(10), first.Value("At"));
        Assert.Equal(ThumbnailFault.Refused, first.Value("Fault"));
        Assert.Equal(234, first.Value("ExitCode"));
        Assert.Equal("it complained", first.Value("Note"));
    }

    [Fact(DisplayName = "a recording that gives a frame at some positions and none at others is warned about once, not each time a drawn frame falls in between, and a frame that is drawn or a source out of reach says nothing")]
    public async Task ARecordingThatGivesAFrameAtSomePositionsIsWarnedAboutOnce()
    {
        HeldRenderer renderer = new(
            framed: asked => asked.At < TimeSpan.FromSeconds(30) ? ThumbnailRender.Refused(234, "it complained") : ThumbnailRender.Drawn(Picture));
        HeldRenderer outOfReach = new(framed: _ => ThumbnailRender.Failed(ThumbnailFault.SourceOutOfReach, "gone"));
        Recording recording = Ended(new ServiceId(1024));
        TroublesToldLately lately = new(TimeProvider.System);
        HeardOf<Scrubber> heard = new();
        HeardOf<Scrubber> quiet = new();

        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(10), Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(40), Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(20), Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(50), Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.FromSeconds(15), Cancel);
        await Scrubber(outOfReach, lately, quiet, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Debug], heard.Lines.Select(line => line.Level));
        Assert.Empty(quiet.Lines);
    }

    [Fact(DisplayName = "a recording that goes on giving no frame for another reason is warned about again, once for each fault")]
    public async Task ARecordingThatGivesNoFrameForAnotherReasonIsWarnedAboutAgain()
    {
        ThumbnailRender gives = ThumbnailRender.Refused(234, "it complained");
        HeldRenderer renderer = new(framed: _ => gives);
        Recording recording = Ended(new ServiceId(1024));
        TroublesToldLately lately = new(TimeProvider.System);
        HeardOf<Scrubber> heard = new();

        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);
        gives = ThumbnailRender.Failed(ThumbnailFault.TimedOut, "it did not answer");
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);
        gives = ThumbnailRender.Refused(234, "it complained");
        await Scrubber(renderer, lately, heard, recording).AtAsync(recording.Id, TimeSpan.Zero, Cancel);

        Assert.Equal([LogLevel.Warning, LogLevel.Warning, LogLevel.Debug, LogLevel.Debug], heard.Lines.Select(line => line.Level));
        Assert.Equal(ThumbnailFault.TimedOut, heard.Lines[1].Value("Fault"));
    }

    [Fact]
    public async Task APositionBeforeTheRecordingBeganIsRefused()
    {
        ArgumentOutOfRangeException refusal = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Scrubber(new HeldRenderer()).AtAsync(RecordingId.New(), TimeSpan.FromSeconds(-1), Cancel));

        Assert.Equal("at", refusal.ParamName);
    }

    [Fact]
    public async Task NoRecordingIdMeansNothingIsLookedUp()
        => Assert.Equal(
            "id",
            (await Assert.ThrowsAsync<ArgumentNullException>(
                () => Scrubber(new HeldRenderer()).AtAsync(null!, TimeSpan.Zero, Cancel))).ParamName);

    private static Scrubber Scrubber(IThumbnailRenderer renderer, params Recording[] held)
        => Scrubber(renderer, new TroublesToldLately(TimeProvider.System), new HeardOf<Scrubber>(), held);

    private static Scrubber Scrubber(IThumbnailRenderer renderer, TroublesToldLately lately, HeardOf<Scrubber> heard, params Recording[] held)
    {
        var recordings = new HeldRecordings();
        recordings.Recordings.AddRange(held);

        return new Scrubber(
            recordings,
            renderer,
            new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Bulk, "/mounted/bulk")] }),
            lately,
            heard);
    }

    private static Recording Begin(ServiceId service, OutputRoot? root = null)
    {
        RecordingId id = RecordingId.New();

        return Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32737), service, new EventId(4098), Noon),
            root ?? Bulk,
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
    }

    private static Recording Ended(ServiceId service, OutputRoot? root = null)
    {
        Recording recording = Begin(service, root);

        recording.Wrote(TimeSpan.FromMinutes(30));
        recording.Abort(Noon.AddMinutes(30));
        recording.Settle(RecordingOutcome.Complete, 1_000, Noon.AddMinutes(30));

        return recording;
    }
}

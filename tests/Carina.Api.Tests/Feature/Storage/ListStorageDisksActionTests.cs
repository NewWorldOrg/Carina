using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class ListStorageDisksActionTests
{
    private const string Path = "/api/storage/disks";

    [Fact(DisplayName = "9.3: the disks are listed with the configured root first, each with its state, its room, the recordings on it and the move leaving it, beside the fixed disk and where the next recording goes")]
    public async Task TheDisksAreListedWithTheirStateRoomRecordingsAndMove()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Tallies = [new DiskTally(StorageDiskFeature.Primary, 22, 9_000, 1)];
        feature.Moves.Hold(
            RecordingMove.Asked(RecordingId.New(), StorageDiskFeature.Primary, StorageDiskFeature.Shelf, 400, StorageDiskFeature.Noon),
            RecordingMove.Asked(RecordingId.New(), StorageDiskFeature.Primary, StorageDiskFeature.Shelf, 500, StorageDiskFeature.Noon)
                .Begun(StorageDiskFeature.Noon)
                .InPlace(StorageDiskFeature.Noon)
                .Finished(StorageDiskFeature.Noon));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync(Path);
        JsonElement data = body.Data();
        JsonElement[] disks = [.. data.GetProperty("disks").EnumerateArray()];

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(data.GetProperty("canFind").GetBoolean());
        Assert.Null(data.Text("fixed"));
        Assert.Equal(StorageDiskFeature.Shelf.Value, data.Text("next"));
        Assert.Equal(
            [("primary", null, true, "inUse", null), (StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, true, "inUse", null)],
            disks.Select(disk => (
                disk.Text("name"),
                disk.Text("folder"),
                disk.GetProperty("inUse").GetBoolean(),
                disk.Text("state"),
                disk.Text("reason"))));
        Assert.Equal(
            (400 * StorageDiskFeature.Terabyte, 800 * StorageDiskFeature.Terabyte, 22, 9_000L, 1),
            (
                disks[0].GetProperty("freeBytes").GetInt64(),
                disks[0].GetProperty("totalBytes").GetInt64(),
                disks[0].GetProperty("recordings").GetInt32(),
                disks[0].GetProperty("recordingBytes").GetInt64(),
                disks[0].GetProperty("recordingsInFlight").GetInt32()));
        Assert.Equal(
            """{"to":"shelf-a-0a1b2c3d","total":2,"done":1,"failed":0,"state":"moving","stopping":false}""",
            disks[0].GetProperty("move").GetRawText());
        Assert.Equal(JsonValueKind.Null, disks[1].GetProperty("move").ValueKind);
    }

    [Fact(DisplayName = "10: the four marks of the screen are four states — recorded to, not used, switched on and not connected, switched on and not writable")]
    public async Task TheFourMarksOfTheScreenAreFourStates()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(
            StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: true),
            StorageDiskFeature.Row(StorageDiskFeature.Attic, StorageDiskFeature.AtticFolder, inUse: true),
            StorageDiskFeature.Row(new OutputRoot("away-c-55667788"), "away-c", inUse: false));
        feature.Driver.Disks =
        [
            StorageDiskFeature.Disk(StorageDiskFeature.ShelfFolder, 0, StorageDiskFeature.Shelf, DiskProblems.NotWritable),
            StorageDiskFeature.Disk("spare-d", 500),
        ];

        (_, JsonElement body) = await feature.GetAsync(Path);

        Assert.Equal(
            [
                ("primary", "inUse", null),
                (StorageDiskFeature.Shelf.Value, "notWritable", "notWritable"),
                (null, "notInUse", null),
                (StorageDiskFeature.Attic.Value, "missing", null),
            ],
            body.Data().GetProperty("disks").EnumerateArray().Select(disk => (disk.Text("name"), disk.Text("state"), disk.Text("reason"))));
    }

    [Fact(DisplayName = "9.3: a disk whose recordings are being encoded says it waits for the use of them")]
    public async Task ADiskWhoseRecordingsAreUsedSaysWhatItWaitsFor()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Hold(Leaving(StorageDiskFeature.Primary, StorageDiskFeature.Shelf));
        feature.Encodes.UnderWay = true;

        JsonElement[] disks = await DisksAsync(feature);

        Assert.Equal(
            """{"to":"shelf-a-0a1b2c3d","total":1,"done":0,"failed":0,"state":"waitingForUse","stopping":false}""",
            disks[0].GetProperty("move").GetRawText());
    }

    [Fact(DisplayName = "9.3: a disk that is away and switched off is listed as missing with its move while the move is not finished, the move can be told to stop by the disk, and the disk goes with the move")]
    public async Task ADiskAwayAndSwitchedOffIsListedWhileItsMoveIsNotFinished()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));
        feature.Moves.Hold(
            Leaving(StorageDiskFeature.Shelf, StorageDiskFeature.Primary).Begun(StorageDiskFeature.Noon),
            Leaving(StorageDiskFeature.Shelf, StorageDiskFeature.Primary));

        JsonElement[] before = await DisksAsync(feature);
        (HttpStatusCode stopped, _) = await feature.SendAsync(
            HttpMethod.Post,
            "/api/storage/moves/stop",
            new { from = StorageDiskFeature.Shelf.Value });
        JsonElement[] stopping = await DisksAsync(feature);
        await feature.Moves.RemoveAsync(Assert.Single(feature.Moves.Rows), CancellationToken.None);
        JsonElement[] after = await DisksAsync(feature);

        Assert.Equal(
            (StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, false, "missing"),
            (before[1].Text("name"), before[1].Text("folder"), before[1].GetProperty("inUse").GetBoolean(), before[1].Text("state")));
        Assert.Equal(
            """{"to":"primary","total":2,"done":0,"failed":0,"state":"waitingForDisk","stopping":false}""",
            before[1].GetProperty("move").GetRawText());
        Assert.Equal(HttpStatusCode.OK, stopped);
        Assert.Equal(
            """{"to":"primary","total":1,"done":0,"failed":0,"state":"waitingForDisk","stopping":true}""",
            stopping[1].GetProperty("move").GetRawText());
        Assert.Equal("primary", Assert.Single(after).Text("name"));
    }

    [Theory(DisplayName = "9.3: why a disk cannot be switched on is answered as the driver's own word, never as a sentence for the screen")]
    [InlineData(DiskProblems.NoRoomLeft)]
    [InlineData(DiskProblems.NotWritable)]
    [InlineData(DiskProblems.Unmeasured)]
    [InlineData(DiskProblems.SharesADisk)]
    [InlineData(DiskProblems.InsideAnotherPlace)]
    [InlineData(DiskProblems.FolderTaken)]
    [InlineData(DiskProblems.FilesUpTo4GB)]
    public async Task WhyADiskCannotBeSwitchedOnIsTheDriversWord(string problem)
    {
        await using var feature = new StorageDiskFeature();
        feature.Driver.Disks = [StorageDiskFeature.Disk("spare-d", 500, problem: problem)];

        (_, JsonElement body) = await feature.GetAsync(Path);
        JsonElement spare = body.Data().GetProperty("disks")[1];

        Assert.Equal(("spare-d", "notInUse", problem), (spare.Text("folder"), spare.Text("state"), spare.Text("reason")));
    }

    [Fact(DisplayName = "9.3 hiddenFromTheApp: a disk the driver found in a folder this process does not see says so, and a word of a newer driver is answered as other")]
    public async Task ADiskThisProcessDoesNotSeeSaysSo()
    {
        await using var feature = new StorageDiskFeature();
        feature.Driver.Disks =
        [
            StorageDiskFeature.Disk("spare-d", 500),
            StorageDiskFeature.Disk("spare-e", 500, problem: "a-word-of-a-newer-driver"),
        ];
        feature.Sight.Hidden.Add("spare-d");

        (_, JsonElement body) = await feature.GetAsync(Path);

        Assert.Equal(
            [null, "hiddenFromTheApp", "other"],
            body.Data().GetProperty("disks").EnumerateArray().Select(disk => disk.Text("reason")));
    }

    [Fact(DisplayName = "9.3: the fixed disk is named, and the next recording goes to it")]
    public async Task TheFixedDiskIsNamedAndTheNextRecordingGoesToIt()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(RecordingDisk.Configured(StorageDiskFeature.Primary, inUse: true, StorageDiskFeature.Noon).Pinned(true, StorageDiskFeature.Noon));

        (_, JsonElement body) = await feature.GetAsync(Path);

        Assert.Equal(("primary", "primary"), (body.Data().Text("fixed"), body.Data().Text("next")));
    }

    [Fact(DisplayName = "9.3: a disk in use this process does not see is not where the next recording goes, though it is the fixed one and has the most room")]
    public async Task ADiskThisProcessDoesNotSeeIsNotWhereTheNextRecordingGoes()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(RecordingDisk.Configured(StorageDiskFeature.Primary, inUse: true, StorageDiskFeature.Noon));
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: true, isFixed: true));
        feature.Sight.Hidden.Add(StorageDiskFeature.ShelfFolder);

        (_, JsonElement body) = await feature.GetAsync(Path);

        Assert.Equal((StorageDiskFeature.Shelf.Value, "primary"), (body.Data().Text("fixed"), body.Data().Text("next")));
    }

    [Fact(DisplayName = "9.3 canFind false: with a driver from before disks were found, only the configured root is recorded to whatever the table says, and the driver is not asked for its disks")]
    public async Task WithAnOlderDriverOnlyTheConfiguredRootIsRecordedTo()
    {
        await using var feature = new StorageDiskFeature();
        feature.ADriverFromBeforeDisksWereFound();
        feature.Disks.Hold(
            RecordingDisk.Configured(StorageDiskFeature.Primary, inUse: false, StorageDiskFeature.Noon),
            StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: true));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync(Path);
        JsonElement only = Assert.Single(body.Data().GetProperty("disks").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(body.Data().GetProperty("canFind").GetBoolean());
        Assert.Equal((null, "primary"), (body.Data().Text("fixed"), body.Data().Text("next")));
        Assert.Equal(("primary", true, "inUse"), (only.Text("name"), only.GetProperty("inUse").GetBoolean(), only.Text("state")));
        Assert.DoesNotContain("disks", feature.Driver.Log);
    }

    [Fact(DisplayName = "9.3: a driver that refuses is answered 502 and one that does not answer 503, each with the refusal as a value, the way GET /api/storage tells the two apart")]
    public async Task ADriverThatRefusesOrDoesNotAnswerIsToldApart()
    {
        await using var refusing = new StorageDiskFeature();
        refusing.TheDriverRefuses();
        await using var silent = new StorageDiskFeature();
        silent.TheDriverDoesNotAnswer();

        (HttpStatusCode refused, JsonElement refusedBody) = await refusing.GetAsync(Path);
        (HttpStatusCode unanswered, JsonElement unansweredBody) = await silent.GetAsync(Path);

        Assert.Equal((HttpStatusCode.BadGateway, "driverRefused"), (refused, refusedBody.Refusal()));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "driverUnreachable"), (unanswered, unansweredBody.Refusal()));
        Assert.False(refusedBody.GetProperty("status").GetBoolean());
    }

    [Fact(DisplayName = "the list says nothing about where on the host a disk is")]
    public async Task TheListSaysNothingAboutWhereOnTheHostADiskIs()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (_, JsonElement body) = await feature.GetAsync(Path);

        Assert.DoesNotContain("/made-up", body.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("carina", body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "nobody who has not signed in may read the disks")]
    public async Task NobodyWhoHasNotSignedInMayReadTheDisks()
    {
        await using var feature = new StorageDiskFeature();
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Get, Path, client: anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(feature.Driver.Log);
    }

    private static RecordingMove Leaving(OutputRoot from, OutputRoot to)
        => RecordingMove.Asked(RecordingId.New(), from, to, 400, StorageDiskFeature.Noon);

    private static async Task<JsonElement[]> DisksAsync(StorageDiskFeature feature)
    {
        (_, JsonElement body) = await feature.GetAsync(Path);

        return [.. body.Data().GetProperty("disks").EnumerateArray()];
    }
}

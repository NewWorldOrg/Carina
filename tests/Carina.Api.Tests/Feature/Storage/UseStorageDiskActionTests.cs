using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Driver;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class UseStorageDiskActionTests
{
    private const string Path = "/api/storage/disks";

    private static readonly object TheShelf = new { folder = StorageDiskFeature.ShelfFolder };

    [Fact(DisplayName = "9.3: a found disk is started by naming its folder — the driver prepares it, its row is written switched on, and the answer is that one disk")]
    public async Task AFoundDiskIsStartedByNamingItsFolder()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);
        RecordingDisk row = Assert.Single(await feature.Disks.ListAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([StorageDiskFeature.ShelfFolder], feature.Driver.Prepared);
        Assert.Equal((StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, true, false), (row.Name, row.Folder?.Value, row.InUse, row.Fixed));
        Assert.Equal(
            (StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, true, "inUse", null, 700 * StorageDiskFeature.Terabyte),
            (
                body.Data().Text("name"),
                body.Data().Text("folder"),
                body.Data().GetProperty("inUse").GetBoolean(),
                body.Data().Text("state"),
                body.Data().Text("reason"),
                body.Data().GetProperty("freeBytes").GetInt64()));
    }

    [Fact(DisplayName = "9.3: a disk just started is one recordings can be moved to at once, without waiting for the driver's next answer")]
    public async Task ADiskJustStartedCanBeMovedToAtOnce()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));

        await feature.SendAsync(HttpMethod.Post, Path, TheShelf);
        (HttpStatusCode status, JsonElement plan) = await feature.SendAsync(HttpMethod.Post, "/api/storage/moves/plan", new { from = "primary" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            [(StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, 1)],
            plan.Data().GetProperty("targets").EnumerateArray().Select(target => (
                target.Text("name"),
                target.Text("folder"),
                target.GetProperty("count").GetInt32())));
    }

    [Fact(DisplayName = "the same request arriving twice starts the disk once: the second is answered the same and writes nothing")]
    public async Task TheSameRequestTwiceStartsTheDiskOnce()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();

        (_, JsonElement first) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);
        int written = feature.Disks.Saves;
        (HttpStatusCode status, JsonElement second) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(first.Data().GetRawText(), second.Data().GetRawText());
        Assert.Equal(written, feature.Disks.Saves);
        Assert.Single(await feature.Disks.ListAsync(CancellationToken.None));
    }

    [Fact(DisplayName = "a process that stopped after the driver prepared the disk and before the row was written leaves a disk that is named and not used, and asking again starts it")]
    public async Task AProcessThatStoppedBeforeTheRowWasWrittenLeavesADiskThatCanBeAskedAgain()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();
        feature.Driver.Disks = [StorageDiskFeature.Disk(StorageDiskFeature.ShelfFolder, 700, StorageDiskFeature.Shelf)];

        (_, JsonElement listed) = await feature.GetAsync(Path);
        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal(
            (StorageDiskFeature.Shelf.Value, false, "notInUse"),
            (
                listed.Data().GetProperty("disks")[1].Text("name"),
                listed.Data().GetProperty("disks")[1].GetProperty("inUse").GetBoolean(),
                listed.Data().GetProperty("disks")[1].Text("state")));
        Assert.Equal((HttpStatusCode.OK, "inUse"), (status, body.Data().Text("state")));
        Assert.True(Assert.Single(await feature.Disks.ListAsync(CancellationToken.None)).InUse);
    }

    [Fact(DisplayName = "9.3 notSupported: a driver from before disks were found is not asked to prepare one, and nothing is written")]
    public async Task AnOlderDriverIsNotAskedToPrepareADisk()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();
        feature.ADriverFromBeforeDisksWereFound();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal((HttpStatusCode.Conflict, "notSupported"), (status, body.Refusal()));
        Assert.Empty(feature.Driver.Prepared);
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Theory(DisplayName = "9.3: what the driver says against preparing a disk is answered as a value — no such folder 404, a disk that cannot be used 409, anything else 502 — and nothing is written")]
    [InlineData(DiskRefusalTitles.UnknownDisk, HttpStatusCode.NotFound, "noSuchDisk")]
    [InlineData(DiskRefusalTitles.DiskNotUsable, HttpStatusCode.Conflict, "cannotBeUsed")]
    [InlineData(DiskRefusalTitles.DiskNotWritable, HttpStatusCode.Conflict, "cannotBeUsed")]
    [InlineData(SessionRefusalTitles.CapabilityMissing, HttpStatusCode.Conflict, "notSupported")]
    [InlineData("draining", HttpStatusCode.BadGateway, "driverRefused")]
    public async Task WhatTheDriverSaysAgainstPreparingIsAnsweredAsAValue(string title, HttpStatusCode expected, string refusal)
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverRefusesToPrepare(title);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal((expected, refusal), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3: a driver that does not answer the asking is 503, and nothing is written")]
    public async Task ADriverThatDoesNotAnswerTheAskingIs503()
    {
        await using var feature = new StorageDiskFeature();
        feature.Driver.Prepares = _ => DriverCall<StorageDiskDto>.Unreachable("The socket was not there.");

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "driverUnreachable"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: a disk the driver prepared and then found full or not writable is not switched on")]
    public async Task ADiskPreparedAndFoundUnusableIsNotSwitchedOn()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf(free: 0, problem: DiskProblems.NoRoomLeft);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Theory(DisplayName = "9.3 cannotBeUsed: a disk whose mark carries a name this process already uses — a root it records to, the place of pictures or of captions, in any case of letters — is not switched on, and no row is written")]
    [InlineData("primary")]
    [InlineData("thumbnails")]
    [InlineData("captions")]
    [InlineData("Thumbnails")]
    public async Task ADiskMarkedWithANameThisProcessUsesIsNotSwitchedOn(string marked)
    {
        await using var feature = new StorageDiskFeature();
        OutputRoot taken = new(marked);
        feature.Driver.Disks = [StorageDiskFeature.Disk(StorageDiskFeature.ShelfFolder, 500, taken)];
        feature.Driver.Prepares = folder => DriverCall<StorageDiskDto>.Reached(StorageDiskFeature.Disk(folder, 500, taken));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);
        (_, JsonElement listed) = await feature.GetAsync(Path);

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
        Assert.Equal(
            [("primary", null, "inUse", null), (null, StorageDiskFeature.ShelfFolder, "notInUse", "nameReserved")],
            listed.Data().GetProperty("disks").EnumerateArray().Select(disk => (
                disk.Text("name"),
                disk.Text("folder"),
                disk.Text("state"),
                disk.Text("reason"))));
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: a disk whose folder this process does not see is not switched on, because nothing recorded to it could be played")]
    public async Task ADiskThisProcessDoesNotSeeIsNotSwitchedOn()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();
        feature.Sight.Hidden.Add(StorageDiskFeature.ShelfFolder);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf);

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (status, body.Refusal()));
        Assert.Contains((StorageDiskFeature.ShelfFolder, true), feature.Sight.Asked);
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Theory(DisplayName = "a request that names no folder is 400, and one that names something no folder can be called is 404 without the driver being asked")]
    [InlineData(null, HttpStatusCode.BadRequest)]
    [InlineData("  ", HttpStatusCode.BadRequest)]
    [InlineData("../elsewhere", HttpStatusCode.NotFound)]
    [InlineData("a/b", HttpStatusCode.NotFound)]
    public async Task ARequestThatNamesNoFolderIsRefused(string? folder, HttpStatusCode expected)
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, new { folder });

        Assert.Equal(expected, status);
        Assert.Empty(feature.Driver.Prepared);
    }

    [Fact(DisplayName = "nobody who has not signed in may start a disk")]
    public async Task NobodyWhoHasNotSignedInMayStartADisk()
    {
        await using var feature = new StorageDiskFeature();
        feature.TheDriverPreparesTheShelf();
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, TheShelf, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(feature.Driver.Prepared);
    }
}

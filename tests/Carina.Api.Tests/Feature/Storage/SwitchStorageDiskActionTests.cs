using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class SwitchStorageDiskActionTests
{
    private static readonly string TheShelf = $"/api/storage/disks/{StorageDiskFeature.Shelf.Value}";

    private static readonly object On = new { inUse = true };

    private static readonly object Off = new { inUse = false };

    [Fact(DisplayName = "9.3: a disk is switched off by its name, its row says so, and the answer is that one disk")]
    public async Task ADiskIsSwitchedOffByItsName()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, Off);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            (StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, false, "notInUse"),
            (body.Data().Text("name"), body.Data().Text("folder"), body.Data().GetProperty("inUse").GetBoolean(), body.Data().Text("state")));
        Assert.False(Assert.Single(await feature.Disks.ListAsync(CancellationToken.None)).InUse);
    }

    [Fact(DisplayName = "9.3: a disk that was switched off is switched on again, and is then where the next recording may go")]
    public async Task ADiskThatWasSwitchedOffIsSwitchedOnAgain()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, On);
        (_, JsonElement listed) = await feature.GetAsync("/api/storage/disks");

        Assert.Equal((HttpStatusCode.OK, true, "inUse"), (status, body.Data().GetProperty("inUse").GetBoolean(), body.Data().Text("state")));
        Assert.Equal(StorageDiskFeature.Shelf.Value, listed.Data().Text("next"));
    }

    [Fact(DisplayName = "9.3: the configured root, which has no row until somebody throws its switch, is switched off while another disk is in use")]
    public async Task TheConfiguredRootIsSwitchedOffWhileAnotherDiskIsInUse()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, "/api/storage/disks/primary", Off);
        IReadOnlyList<RecordingDisk> rows = await feature.Disks.ListAsync(CancellationToken.None);

        Assert.Equal((HttpStatusCode.OK, "primary", null, "notInUse"), (status, body.Data().Text("name"), body.Data().Text("folder"), body.Data().Text("state")));
        Assert.Equal([("primary", false), (StorageDiskFeature.Shelf.Value, true)], rows.Select(row => (row.Name.Value, row.InUse)));
    }

    [Fact(DisplayName = "9.3 lastOne: the last disk in use is not switched off, and nothing is written")]
    public async Task TheLastDiskInUseIsNotSwitchedOff()
    {
        await using var feature = new StorageDiskFeature();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, "/api/storage/disks/primary", Off);

        Assert.Equal((HttpStatusCode.Conflict, "lastOne"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3: switching the fixed disk off lets go of the fixing, so new recordings are placed by the room each disk has")]
    public async Task SwitchingTheFixedDiskOffLetsGoOfTheFixing()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: true, isFixed: true));

        await feature.SendAsync(HttpMethod.Put, TheShelf, Off);
        (_, JsonElement listed) = await feature.GetAsync("/api/storage/disks");

        Assert.Equal((null, "primary"), (listed.Data().Text("fixed"), listed.Data().Text("next")));
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: a disk with a reason against it is not switched on, and nothing is written")]
    public async Task ADiskWithAReasonAgainstItIsNotSwitchedOn()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));
        feature.Driver.Disks = [StorageDiskFeature.Disk(StorageDiskFeature.ShelfFolder, 0, StorageDiskFeature.Shelf, DiskProblems.NotWritable)];

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, On);

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: a disk this process does not see is not switched on")]
    public async Task ADiskThisProcessDoesNotSeeIsNotSwitchedOn()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));
        feature.Driver.Disks = [StorageDiskFeature.Disk(StorageDiskFeature.ShelfFolder, 700, StorageDiskFeature.Shelf)];
        feature.Sight.Hidden.Add(StorageDiskFeature.ShelfFolder);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, On);

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3: a disk found under the name of the place of pictures is not switched on by that name, whether or not a row was written under it earlier, and nothing is written")]
    public async Task ADiskUnderATakenNameIsNotSwitchedOnByThatName()
    {
        await using var feature = new StorageDiskFeature();
        OutputRoot taken = new("thumbnails");
        feature.Driver.Disks = [StorageDiskFeature.Disk(StorageDiskFeature.ShelfFolder, 500, taken)];

        (HttpStatusCode unknown, JsonElement nobody) = await feature.SendAsync(HttpMethod.Put, "/api/storage/disks/thumbnails", On);
        feature.Disks.Hold(StorageDiskFeature.Row(taken, StorageDiskFeature.ShelfFolder, inUse: false));
        int written = feature.Disks.Saves;
        (HttpStatusCode known, JsonElement refused) = await feature.SendAsync(HttpMethod.Put, "/api/storage/disks/thumbnails", On);

        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (unknown, nobody.Refusal()));
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (known, refused.Refusal()));
        Assert.Equal(written, feature.Disks.Saves);
        Assert.DoesNotContain(await feature.Disks.ListAsync(CancellationToken.None), row => row.InUse);
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: a disk that is known and not connected is not switched on, and a name nobody knows is 404")]
    public async Task ADiskThatIsNotConnectedIsNotSwitchedOnAndAnUnknownNameIs404()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));

        (HttpStatusCode away, JsonElement awayBody) = await feature.SendAsync(HttpMethod.Put, TheShelf, On);
        (HttpStatusCode unknown, JsonElement unknownBody) = await feature.SendAsync(HttpMethod.Put, "/api/storage/disks/nobody-knows", On);
        (HttpStatusCode unknownOff, JsonElement unknownOffBody) = await feature.SendAsync(HttpMethod.Put, "/api/storage/disks/nobody-knows", Off);

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (away, awayBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (unknown, unknownBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (unknownOff, unknownOffBody.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Theory(DisplayName = "9.3 cannotBeUsed: a disk that is not connected and is on the list only because a move names it is not switched on — the disk the move leaves, the one it goes to, or the configured root — and nothing is written")]
    [InlineData("shelf-a-0a1b2c3d", "attic-b-11223344")]
    [InlineData("attic-b-11223344", "shelf-a-0a1b2c3d")]
    [InlineData("shelf-a-0a1b2c3d", "primary")]
    [InlineData("primary", "shelf-a-0a1b2c3d")]
    public async Task ADiskListedOnlyForItsMoveIsNotSwitchedOn(string away, string other)
    {
        await using var feature = new StorageDiskFeature();
        OutputRoot third = new("third-c-55667788");
        feature.Disks.Hold(
            StorageDiskFeature.Row(new OutputRoot(away), away == "primary" ? null : "folder-of-it", inUse: false),
            StorageDiskFeature.Row(third, "third-c", inUse: true));
        feature.Driver.Roots = [StorageDiskFeature.Room(third, 700 * StorageDiskFeature.Terabyte, "third-c")];
        feature.Driver.Disks = [StorageDiskFeature.Disk("third-c", 700 * StorageDiskFeature.Terabyte, third)];
        feature.Moves.Hold(
            RecordingMove.Asked(RecordingId.New(), new OutputRoot(away), new OutputRoot(other), 900, StorageDiskFeature.Noon),
            RecordingMove.Asked(RecordingId.New(), new OutputRoot(other), new OutputRoot(away), 900, StorageDiskFeature.Noon));
        int written = feature.Disks.Saves;

        (_, JsonElement listed) = await feature.GetAsync("/api/storage/disks");
        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, $"/api/storage/disks/{away}", On);

        Assert.Equal(
            (false, "missing", null),
            listed.Data().GetProperty("disks").EnumerateArray()
                .Where(disk => disk.Text("name") == away)
                .Select(disk => (disk.GetProperty("inUse").GetBoolean(), disk.Text("state"), disk.Text("reason")))
                .Single());
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (status, body.Refusal()));
        Assert.Equal(written, feature.Disks.Saves);
    }

    [Theory(DisplayName = "9.3: a disk that is not connected and is on the list only because recordings could not be moved off it cannot be switched on, fixed or moved to, is switched off already, and does not count as a disk in use when the last one is switched off")]
    [InlineData("shelf-a-0a1b2c3d")]
    [InlineData("primary")]
    public async Task ADiskListedOnlyForItsFailuresIsNowhereToRecord(string away)
    {
        await using var feature = new StorageDiskFeature();
        OutputRoot third = new("third-c-55667788");
        string line = $"/api/storage/disks/{away}";
        feature.Disks.Hold(
            StorageDiskFeature.Row(new OutputRoot(away), away == "primary" ? null : "folder-of-it", inUse: false),
            StorageDiskFeature.Row(StorageDiskFeature.Primary, null, inUse: false),
            StorageDiskFeature.Row(third, "third-c", inUse: true));
        feature.Driver.Roots = [StorageDiskFeature.Room(third, 700 * StorageDiskFeature.Terabyte, "third-c")];
        feature.Driver.Disks = [StorageDiskFeature.Disk("third-c", 700 * StorageDiskFeature.Terabyte, third)];
        feature.Moves.Hold(
            RecordingMove.Asked(RecordingId.New(), new OutputRoot(away), third, 900, StorageDiskFeature.Noon)
                .Begun(StorageDiskFeature.Noon)
                .GivenUp("copyFailed", StorageDiskFeature.Noon));
        MoveCandidate kept = StorageDiskFeature.Recorded(third, 900);
        feature.Moves.Keep(kept);
        int written = feature.Disks.Saves;

        (HttpStatusCode on, JsonElement onBody) = await feature.SendAsync(HttpMethod.Put, line, On);
        (HttpStatusCode off, JsonElement offBody) = await feature.SendAsync(HttpMethod.Put, line, Off);
        (HttpStatusCode last, JsonElement lastBody) = await feature.SendAsync(HttpMethod.Put, $"/api/storage/disks/{third.Value}", Off);
        (HttpStatusCode pinned, JsonElement pinnedBody) = await feature.SendAsync(
            HttpMethod.Put,
            "/api/storage/destination",
            new { @fixed = away });
        (HttpStatusCode moved, JsonElement movedBody) = await feature.SendAsync(
            HttpMethod.Post,
            "/api/storage/moves",
            new { ids = new[] { kept.Id.Wire }, to = away });
        (_, JsonElement listed) = await feature.GetAsync("/api/storage/disks");

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (on, onBody.Refusal()));
        Assert.Equal((HttpStatusCode.OK, "missing"), (off, offBody.Data().Text("state")));
        Assert.Equal((HttpStatusCode.Conflict, "lastOne"), (last, lastBody.Refusal()));
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (pinned, pinnedBody.Refusal()));
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (moved, movedBody.Refusal()));
        Assert.Equal((null, third.Value), (listed.Data().Text("fixed"), listed.Data().Text("next")));
        Assert.Equal(written, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3 lastOne only: a disk is switched off while the driver does not answer, and the answer is told by the table alone")]
    public async Task ADiskIsSwitchedOffWhileTheDriverDoesNotAnswer()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.TheDriverDoesNotAnswer();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, Off);

        Assert.Equal(
            (HttpStatusCode.OK, StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, false, "notInUse", 0L),
            (
                status,
                body.Data().Text("name"),
                body.Data().Text("folder"),
                body.Data().GetProperty("inUse").GetBoolean(),
                body.Data().Text("state"),
                body.Data().GetProperty("freeBytes").GetInt64()));
    }

    [Fact(DisplayName = "9.3: a disk is not switched on while the driver does not say whether it can be written to")]
    public async Task ADiskIsNotSwitchedOnWhileTheDriverDoesNotAnswer()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));
        int written = feature.Disks.Saves;
        feature.TheDriverDoesNotAnswer();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, On);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "driverUnreachable"), (status, body.Refusal()));
        Assert.Equal(written, feature.Disks.Saves);
    }

    [Theory(DisplayName = "the same request arriving twice throws the switch once: the second is answered the same and writes nothing")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSameRequestTwiceThrowsTheSwitchOnce(bool inUse)
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, !inUse));

        (_, JsonElement first) = await feature.SendAsync(HttpMethod.Put, TheShelf, new { inUse });
        int written = feature.Disks.Saves;
        (HttpStatusCode status, JsonElement second) = await feature.SendAsync(HttpMethod.Put, TheShelf, new { inUse });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(first.Data().GetRawText(), second.Data().GetRawText());
        Assert.Equal((1, written), (written, feature.Disks.Saves));
    }

    [Theory(DisplayName = "9.3 notSupported: with a driver from before disks were found no switch is thrown, and nothing is written")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithAnOlderDriverNoSwitchIsThrown(bool inUse)
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.ADriverFromBeforeDisksWereFound();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, new { inUse });

        Assert.Equal((HttpStatusCode.Conflict, "notSupported"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "a request that does not say which way the switch goes is 400, and nothing is written")]
    public async Task ARequestThatDoesNotSayWhichWayIs400()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, TheShelf, new { });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("inUse", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "nobody who has not signed in may throw a switch")]
    public async Task NobodyWhoHasNotSignedInMayThrowASwitch()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Put, TheShelf, Off, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(0, feature.Disks.Saves);
    }
}

using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Recordings;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class PutStorageDestinationActionTests
{
    private const string Path = "/api/storage/destination";

    [Fact(DisplayName = "9.3: new recordings are fixed to one disk by its name, and the answer says which disk is fixed and where the next recording goes")]
    public async Task NewRecordingsAreFixedToOneDisk()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = "primary" });
        IReadOnlyList<RecordingDisk> rows = await feature.Disks.ListAsync(CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"fixed":"primary","next":"primary"}""", body.Data().GetRawText());
        Assert.Equal(
            [("primary", true, true), (StorageDiskFeature.Shelf.Value, true, false)],
            rows.Select(row => (row.Name.Value, row.InUse, row.Fixed)));
    }

    [Fact(DisplayName = "9.3: sending null goes back to automatic, and the next recording goes to the disk with the most room")]
    public async Task SendingNullGoesBackToAutomatic()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(RecordingDisk.Configured(StorageDiskFeature.Primary, inUse: true, StorageDiskFeature.Noon).Pinned(true, StorageDiskFeature.Noon));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = (string?)null });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((null, StorageDiskFeature.Shelf.Value), (body.Data().Text("fixed"), body.Data().Text("next")));
        Assert.DoesNotContain(await feature.Disks.ListAsync(CancellationToken.None), row => row.Fixed);
    }

    [Fact(DisplayName = "9.3: fixing another disk lets go of the first, so one disk at most is fixed")]
    public async Task FixingAnotherDiskLetsGoOfTheFirst()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = "primary" });

        (_, JsonElement body) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = StorageDiskFeature.Shelf.Value });
        IReadOnlyList<RecordingDisk> rows = await feature.Disks.ListAsync(CancellationToken.None);

        Assert.Equal(StorageDiskFeature.Shelf.Value, body.Data().Text("fixed"));
        Assert.Equal([StorageDiskFeature.Shelf], rows.Where(row => row.Fixed).Select(row => row.Name));
    }

    [Fact(DisplayName = "9.3: a name nobody knows is 404, and a disk that is not in use is 409 cannotBeUsed; nothing is written either way")]
    public async Task AnUnknownNameIs404AndADiskNotInUseIs409()
    {
        await using var feature = new StorageDiskFeature();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Shelf, StorageDiskFeature.ShelfFolder, inUse: false));

        (HttpStatusCode unknown, JsonElement unknownBody) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = "nobody-knows" });
        (HttpStatusCode unused, JsonElement unusedBody) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = StorageDiskFeature.Shelf.Value });

        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (unknown, unknownBody.Refusal()));
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (unused, unusedBody.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "the same request arriving twice fixes the disk once: the second is answered the same and writes nothing")]
    public async Task TheSameRequestTwiceFixesTheDiskOnce()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (_, JsonElement first) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = StorageDiskFeature.Shelf.Value });
        int written = feature.Disks.Saves;
        (HttpStatusCode status, JsonElement second) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = StorageDiskFeature.Shelf.Value });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(first.Data().GetRawText(), second.Data().GetRawText());
        Assert.Equal(written, feature.Disks.Saves);
    }

    [Fact(DisplayName = "9.3: the fixing is written while the driver does not answer, and where the next recording goes is left unsaid")]
    public async Task TheFixingIsWrittenWhileTheDriverDoesNotAnswer()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.TheDriverDoesNotAnswer();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = StorageDiskFeature.Shelf.Value });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((StorageDiskFeature.Shelf.Value, null), (body.Data().Text("fixed"), body.Data().Text("next")));
        Assert.True(Assert.Single(await feature.Disks.ListAsync(CancellationToken.None)).Fixed);
    }

    [Fact(DisplayName = "9.3 notSupported: with a driver from before disks were found nothing is fixed, and nothing is written")]
    public async Task WithAnOlderDriverNothingIsFixed()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.ADriverFromBeforeDisksWereFound();

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = StorageDiskFeature.Shelf.Value });

        Assert.Equal((HttpStatusCode.Conflict, "notSupported"), (status, body.Refusal()));
        Assert.Equal(0, feature.Disks.Saves);
    }

    [Fact(DisplayName = "nobody who has not signed in may fix a disk")]
    public async Task NobodyWhoHasNotSignedInMayFixADisk()
    {
        await using var feature = new StorageDiskFeature();
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Put, Path, new { @fixed = "primary" }, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(0, feature.Disks.Saves);
    }
}

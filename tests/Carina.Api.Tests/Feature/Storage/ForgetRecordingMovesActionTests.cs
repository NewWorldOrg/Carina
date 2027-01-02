using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Events;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class ForgetRecordingMovesActionTests
{
    private const string Path = "/api/storage/moves/forget";

    private static readonly object FromPrimary = new { from = "primary" };

    [Fact(DisplayName = "9.3: the failed moves of a disk are forgotten and the answer says how many; a move that waits, is copied, is switched or is done stays")]
    public async Task TheFailedMovesOfADiskAreForgotten()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        RecordingMove[] stays =
        [
            Asked(StorageDiskFeature.Primary),
            Asked(StorageDiskFeature.Primary).Begun(StorageDiskFeature.Noon),
            Asked(StorageDiskFeature.Primary).Begun(StorageDiskFeature.Noon).InPlace(StorageDiskFeature.Noon),
            Asked(StorageDiskFeature.Primary).Begun(StorageDiskFeature.Noon).InPlace(StorageDiskFeature.Noon).Finished(StorageDiskFeature.Noon),
            Failed(StorageDiskFeature.Shelf),
        ];
        feature.Moves.Hold([.. stays, Failed(StorageDiskFeature.Primary), Failed(StorageDiskFeature.Primary)]);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);
        (HttpStatusCode again, JsonElement againBody) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"from":"primary","forgotten":2}""", body.Data().GetRawText());
        Assert.Equal((HttpStatusCode.OK, 0), (again, againBody.Data().GetProperty("forgotten").GetInt32()));
        Assert.Equal(
            stays.Select(row => (row.RecordingId, row.Step)).OrderBy(row => row.RecordingId.Value),
            feature.Moves.Rows.Select(row => (row.RecordingId, row.Step)).OrderBy(row => row.RecordingId.Value));
    }

    [Fact(DisplayName = "9.3: the failed moves of the recordings named are forgotten and no other, and the answer names no disk")]
    public async Task TheFailedMovesOfTheRecordingsNamedAreForgotten()
    {
        await using var feature = new StorageDiskFeature();
        RecordingMove failed = Failed(StorageDiskFeature.Primary);
        RecordingMove waiting = Asked(StorageDiskFeature.Primary);
        RecordingMove other = Failed(StorageDiskFeature.Primary);
        feature.Moves.Hold(failed, waiting, other);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { failed.RecordingId.Wire, waiting.RecordingId.Wire } });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"from":null,"forgotten":1}""", body.Data().GetRawText());
        Assert.Equal(
            new[] { waiting.RecordingId, other.RecordingId }.OrderBy(id => id.Value),
            feature.Moves.Rows.Select(row => row.RecordingId).OrderBy(id => id.Value));
    }

    [Fact(DisplayName = "failures that are forgotten are told to the pages that are open, and forgetting nothing tells nothing")]
    public async Task AForgettingIsToldOnce()
    {
        await using var feature = new StorageDiskFeature();
        feature.Moves.Hold(Failed(StorageDiskFeature.Primary));

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);
        AppEventName[] first = [.. feature.Events.Signalled];
        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal([AppEventName.Recordings], first);
        Assert.Equal(first, feature.Events.Signalled);
    }

    [Fact(DisplayName = "9.3: once its failures are forgotten a disk says nothing of a move any more")]
    public async Task ADiskWhoseFailuresAreForgottenSaysNothingOfAMove()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Hold(Failed(StorageDiskFeature.Primary));

        (_, JsonElement before) = await feature.GetAsync("/api/storage/disks");
        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);
        (_, JsonElement after) = await feature.GetAsync("/api/storage/disks");

        Assert.Equal(1, before.Data().GetProperty("disks")[0].GetProperty("move").GetProperty("failed").GetInt32());
        Assert.Equal(JsonValueKind.Null, after.Data().GetProperty("disks")[0].GetProperty("move").ValueKind);
    }

    [Theory(DisplayName = "9.3: a disk that is away and switched off, or the configured root, stays listed as missing with its ended move until its failures are forgotten by the disk, and the disk they were to go to is not listed for them")]
    [InlineData("shelf-a-0a1b2c3d", "attic-b-11223344")]
    [InlineData("primary", "shelf-a-0a1b2c3d")]
    public async Task ADiskAwayIsListedUntilItsFailuresAreForgotten(string away, string other)
    {
        await using var feature = new StorageDiskFeature();
        OutputRoot third = new("third-c-55667788");
        feature.Disks.Hold(
            StorageDiskFeature.Row(new OutputRoot(away), away == "primary" ? null : "folder-of-it", inUse: false),
            StorageDiskFeature.Row(new OutputRoot(other), "folder-of-the-other", inUse: false),
            StorageDiskFeature.Row(third, "third-c", inUse: true));
        feature.Driver.Roots = [StorageDiskFeature.Room(third, 700 * StorageDiskFeature.Terabyte, "third-c")];
        feature.Driver.Disks = [StorageDiskFeature.Disk("third-c", 700 * StorageDiskFeature.Terabyte, third)];
        feature.Moves.Hold(
            RecordingMove.Asked(RecordingId.New(), new OutputRoot(away), new OutputRoot(other), 900, StorageDiskFeature.Noon)
                .Begun(StorageDiskFeature.Noon)
                .GivenUp("copyFailed", StorageDiskFeature.Noon));

        (_, JsonElement before) = await feature.GetAsync("/api/storage/disks");
        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, new { from = away });
        (_, JsonElement after) = await feature.GetAsync("/api/storage/disks");

        JsonElement[] listed = [.. before.Data().GetProperty("disks").EnumerateArray()];
        JsonElement held = listed.Single(disk => disk.Text("name") == away);
        Assert.Equal((false, "missing", null), (held.GetProperty("inUse").GetBoolean(), held.Text("state"), held.Text("reason")));
        Assert.Equal(
            $$"""{"to":"{{other}}","total":1,"done":0,"failed":1,"state":"ended","stopping":false}""",
            held.GetProperty("move").GetRawText());
        Assert.DoesNotContain(listed, disk => disk.Text("name") == other);
        Assert.Equal((HttpStatusCode.OK, 1), (status, body.Data().GetProperty("forgotten").GetInt32()));
        Assert.DoesNotContain(after.Data().GetProperty("disks").EnumerateArray(), disk => disk.Text("name") == away);
    }

    [Fact(DisplayName = "9.3: failures are forgotten whatever the driver is, because forgetting only writes the table")]
    public async Task FailuresAreForgottenWhateverTheDriverIs()
    {
        await using var feature = new StorageDiskFeature();
        feature.Moves.Hold(Failed(StorageDiskFeature.Primary));
        feature.TheDriverDoesNotAnswer();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3: a disk nobody knows, a name no disk can have and recordings none of which is there are 404, and a recording that is there without a failure is 200 with nothing forgotten")]
    public async Task AnUnknownDiskOrRecordingIs404()
    {
        await using var feature = new StorageDiskFeature();
        MoveCandidate kept = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        feature.Moves.Keep(kept);

        (HttpStatusCode unknown, JsonElement unknownBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "nobody-knows" });
        (HttpStatusCode notAName, JsonElement notANameBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = new string('x', 65) });
        (HttpStatusCode gone, JsonElement goneBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { RecordingId.New().Wire } });
        (HttpStatusCode there, JsonElement thereBody) = await feature.SendAsync(HttpMethod.Post, Path, new { ids = new[] { kept.Id.Wire } });

        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (unknown, unknownBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (notAName, notANameBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchRecording"), (gone, goneBody.Refusal()));
        Assert.Equal((HttpStatusCode.OK, 0), (there, thereBody.Data().GetProperty("forgotten").GetInt32()));
    }

    [Fact(DisplayName = "9.3: a forgetting that names both a disk and recordings, neither, no recording, more than 1000, a blank disk or something that is not an id is 400, and nothing is forgotten")]
    public async Task AForgettingThatNamesNothingOrTooMuchIs400()
    {
        await using var feature = new StorageDiskFeature();
        RecordingMove failed = Failed(StorageDiskFeature.Primary);
        feature.Moves.Hold(failed);
        string[] one = [failed.RecordingId.Wire];

        object[] bodies =
        [
            new { from = "primary", ids = one },
            new { },
            new { ids = Array.Empty<string>() },
            new { ids = (string[])[.. one, .. Enumerable.Range(0, 1000).Select(_ => RecordingId.New().Wire)] },
            new { from = " " },
            new { ids = (string[])[.. one, "not-an-id"] },
        ];
        List<HttpStatusCode> answered = [];

        foreach (object body in bodies)
        {
            answered.Add((await feature.SendAsync(HttpMethod.Post, Path, body)).Status);
        }

        Assert.All(answered, status => Assert.Equal(HttpStatusCode.BadRequest, status));
        Assert.Single(feature.Moves.Rows);
    }

    [Fact(DisplayName = "nobody who has not signed in may forget why a move failed")]
    public async Task NobodyWhoHasNotSignedInMayForgetAFailure()
    {
        await using var feature = new StorageDiskFeature();
        feature.Moves.Hold(Failed(StorageDiskFeature.Primary));
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Single(feature.Moves.Rows);
    }

    private static RecordingMove Asked(OutputRoot from)
        => RecordingMove.Asked(
            RecordingId.New(),
            from,
            from.Equals(StorageDiskFeature.Shelf) ? StorageDiskFeature.Primary : StorageDiskFeature.Shelf,
            900,
            StorageDiskFeature.Noon);

    private static RecordingMove Failed(OutputRoot from)
        => Asked(from).Begun(StorageDiskFeature.Noon).GivenUp("copyFailed", StorageDiskFeature.Noon);
}

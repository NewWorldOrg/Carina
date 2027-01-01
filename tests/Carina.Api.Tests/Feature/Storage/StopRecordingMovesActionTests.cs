using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Events;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class StopRecordingMovesActionTests
{
    private const string Path = "/api/storage/moves/stop";

    private static readonly object FromPrimary = new { from = "primary" };

    [Fact(DisplayName = "9.3: the moves leaving a disk are stopped — the ones that wait are taken away, the one being copied is told to stop, and the answer says how many")]
    public async Task TheMovesLeavingADiskAreStopped()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        RecordingMove copying = Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf).Begun(StorageDiskFeature.Noon);
        feature.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf), copying);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);
        RecordingMove left = Assert.Single(feature.Moves.Rows);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"from":"primary","stopped":2}""", body.Data().GetRawText());
        Assert.Equal((copying.RecordingId, RecordingMoveStep.Copying, true), (left.RecordingId, left.Step, left.StopAsked));
    }

    [Fact(DisplayName = "9.3: only the moves leaving the named disk are stopped")]
    public async Task OnlyTheMovesLeavingTheNamedDiskAreStopped()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        RecordingMove elsewhere = Asked(StorageDiskFeature.Shelf, StorageDiskFeature.Primary);
        feature.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf), elsewhere);

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal([elsewhere.RecordingId], feature.Moves.Rows.Select(row => row.RecordingId));
    }

    [Fact(DisplayName = "moves that are stopped are told to the pages that are open, and a stop that stops nothing tells nothing")]
    public async Task AStopIsToldOnce()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf));

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);
        AppEventName[] first = [.. feature.Events.Signalled];
        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal([AppEventName.Recordings], first);
        Assert.Equal(first, feature.Events.Signalled);
    }

    [Fact(DisplayName = "the same stop arriving twice stops each move once: the second is answered 200 with nothing stopped")]
    public async Task TheSameStopTwiceStopsEachMoveOnce()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Hold(
            Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf),
            Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf).Begun(StorageDiskFeature.Noon));

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);
        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal((HttpStatusCode.OK, 0), (status, body.Data().GetProperty("stopped").GetInt32()));
        Assert.True(Assert.Single(feature.Moves.Rows).StopAsked);
    }

    [Fact(DisplayName = "9.3: moves are stopped whatever the driver is — one from before recordings were moved, or one that does not answer — because stopping only writes the table")]
    public async Task MovesAreStoppedWhateverTheDriverIs()
    {
        await using var older = new StorageDiskFeature();
        older.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf));
        older.ADriverFromBeforeDisksWereFound();
        await using var silent = new StorageDiskFeature();
        silent.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf));
        silent.TheDriverDoesNotAnswer();

        (HttpStatusCode old, _) = await older.SendAsync(HttpMethod.Post, Path, FromPrimary);
        (HttpStatusCode unanswered, _) = await silent.SendAsync(HttpMethod.Post, Path, FromPrimary);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (old, unanswered));
        Assert.Empty(older.Moves.Rows);
        Assert.Empty(silent.Moves.Rows);
    }

    [Fact(DisplayName = "9.3: with a driver from before disks were found the list is the configured root alone and names no move, and the moves the recordings still tell of are stopped by the ids of those recordings, and by the disk they leave although the list does not name it")]
    public async Task WithAnOlderDriverTheMovesOfTheRecordingsNamedAreStopped()
    {
        await using var feature = new StorageDiskFeature();
        RecordingMove copying = Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf).Begun(StorageDiskFeature.Noon);
        RecordingMove switched = Asked(StorageDiskFeature.Shelf, StorageDiskFeature.Primary)
            .Begun(StorageDiskFeature.Noon)
            .InPlace(StorageDiskFeature.Noon);
        feature.Moves.Hold(copying, switched);
        feature.ADriverFromBeforeDisksWereFound();

        (_, JsonElement listed) = await feature.GetAsync("/api/storage/disks");
        (HttpStatusCode named, JsonElement namedBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { copying.RecordingId.Wire } });
        (HttpStatusCode left, JsonElement leftBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { from = StorageDiskFeature.Shelf.Value });

        Assert.False(listed.Data().GetProperty("canFind").GetBoolean());
        Assert.Equal(
            [("primary", JsonValueKind.Null)],
            listed.Data().GetProperty("disks").EnumerateArray().Select(disk => (disk.Text("name"), disk.GetProperty("move").ValueKind)));
        Assert.Equal((HttpStatusCode.OK, 1), (named, namedBody.Data().GetProperty("stopped").GetInt32()));
        Assert.Equal((HttpStatusCode.OK, 1), (left, leftBody.Data().GetProperty("stopped").GetInt32()));
        Assert.All(feature.Moves.Rows, row => Assert.True(row.StopAsked));
    }

    [Fact(DisplayName = "9.3: the moves of the recordings named are stopped and no other, and the answer names no disk")]
    public async Task TheMovesOfTheRecordingsNamedAreStopped()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        RecordingMove waiting = Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf);
        RecordingMove copying = Asked(StorageDiskFeature.Shelf, StorageDiskFeature.Primary).Begun(StorageDiskFeature.Noon);
        RecordingMove other = Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf);
        feature.Moves.Hold(waiting, copying, other);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { waiting.RecordingId.Wire, copying.RecordingId.Wire } });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"from":null,"stopped":2}""", body.Data().GetRawText());
        Assert.Equal(
            new[] { (copying.RecordingId, true), (other.RecordingId, false) }.OrderBy(row => row.Item1.Value),
            feature.Moves.Rows.Select(row => (row.RecordingId, row.StopAsked)).OrderBy(row => row.RecordingId.Value));
    }

    [Fact(DisplayName = "9.3: a stop that names recordings with no move is answered 200 with nothing stopped while one of them is there, and 404 noSuchRecording when none is")]
    public async Task AStopThatNamesRecordingsWithoutAMoveStopsNothing()
    {
        await using var feature = new StorageDiskFeature();
        MoveCandidate kept = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        feature.Moves.Keep(kept);

        (HttpStatusCode there, JsonElement thereBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { kept.Id.Wire, RecordingId.New().Wire } });
        (HttpStatusCode gone, JsonElement goneBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { RecordingId.New().Wire } });

        Assert.Equal((HttpStatusCode.OK, 0), (there, thereBody.Data().GetProperty("stopped").GetInt32()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchRecording"), (gone, goneBody.Refusal()));
    }

    [Fact(DisplayName = "9.3: a stop that names both a disk and recordings, neither, no recording, more than 1000, a blank disk or something that is not an id is 400, and nothing is stopped")]
    public async Task AStopThatNamesNothingOrTooMuchIs400()
    {
        await using var feature = new StorageDiskFeature();
        RecordingMove waiting = Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf);
        feature.Moves.Hold(waiting);
        string[] one = [waiting.RecordingId.Wire];

        object[] bodies =
        [
            new { from = "primary", ids = one },
            new { from = new string('x', 65), ids = one },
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
        Assert.False(Assert.Single(feature.Moves.Rows).StopAsked);
    }

    [Fact(DisplayName = "9.3: a disk nobody knows, and a name no disk can have, are 404, and a stop that names no disk is 400; nothing is stopped")]
    public async Task AnUnknownDiskIs404AndNoDiskIs400()
    {
        await using var feature = new StorageDiskFeature();
        feature.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf));

        (HttpStatusCode unknown, JsonElement unknownBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "nobody-knows" });
        (HttpStatusCode notAName, JsonElement notANameBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = new string('x', 65) });
        (HttpStatusCode unnamed, _) = await feature.SendAsync(HttpMethod.Post, Path, new { });

        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (unknown, unknownBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (notAName, notANameBody.Refusal()));
        Assert.Equal(HttpStatusCode.BadRequest, unnamed);
        Assert.Single(feature.Moves.Rows);
    }

    [Fact(DisplayName = "nobody who has not signed in may stop a move")]
    public async Task NobodyWhoHasNotSignedInMayStopAMove()
    {
        await using var feature = new StorageDiskFeature();
        feature.Moves.Hold(Asked(StorageDiskFeature.Primary, StorageDiskFeature.Shelf));
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimary, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Single(feature.Moves.Rows);
    }

    private static RecordingMove Asked(OutputRoot from, OutputRoot to)
        => RecordingMove.Asked(RecordingId.New(), from, to, 900, StorageDiskFeature.Noon);
}

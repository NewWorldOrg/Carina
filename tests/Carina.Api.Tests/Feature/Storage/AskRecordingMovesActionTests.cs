using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Events;
using Carina.Domain.Recordings;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class AskRecordingMovesActionTests
{
    private const string Path = "/api/storage/moves";

    private static readonly object FromPrimaryToTheShelf = new { from = "primary", to = StorageDiskFeature.Shelf.Value };

    [Fact(DisplayName = "9.3: everything on a disk is asked to move to another — 202, a waiting row for each recording, and how many rows were written")]
    public async Task EverythingOnADiskIsAskedToMove()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(
            StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900),
            StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 1_100),
            StorageDiskFeature.Recorded(StorageDiskFeature.Shelf, 500));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("""{"to":"shelf-a-0a1b2c3d","total":2,"alreadyThere":0}""", body.Data().GetRawText());
        Assert.Equal(
            [(StorageDiskFeature.Primary, StorageDiskFeature.Shelf, RecordingMoveStep.Waiting), (StorageDiskFeature.Primary, StorageDiskFeature.Shelf, RecordingMoveStep.Waiting)],
            feature.Moves.Rows.Select(row => (row.From, row.To, row.Step)));
    }

    [Fact(DisplayName = "9.3: chosen recordings are asked to move, one alone or several, and the ones already on the disk are skipped and counted")]
    public async Task ChosenRecordingsAreAskedToMove()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        MoveCandidate onPrimary = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        MoveCandidate onTheShelf = StorageDiskFeature.Recorded(StorageDiskFeature.Shelf, 500);
        feature.Moves.Keep(onPrimary, onTheShelf, StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 700));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { onPrimary.Id.Wire, onTheShelf.Id.Wire }, to = StorageDiskFeature.Shelf.Value });

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal((1, 1), (body.Data().GetProperty("total").GetInt32(), body.Data().GetProperty("alreadyThere").GetInt32()));
        Assert.Equal([onPrimary.Id], feature.Moves.Rows.Select(row => row.RecordingId));
    }

    [Fact(DisplayName = "the same asking arriving twice writes each row once: the second is accepted and writes none")]
    public async Task TheSameAskingTwiceWritesEachRowOnce()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900), StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 1_100));

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);
        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal((HttpStatusCode.Accepted, 0), (status, body.Data().GetProperty("total").GetInt32()));
        Assert.Equal(2, feature.Moves.Rows.Count);
    }

    [Fact(DisplayName = "a move asked for is told to the pages that are open, and asking again for what is already asked tells nothing")]
    public async Task AMoveAskedForIsToldOnce()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);
        AppEventName[] first = [.. feature.Events.Signalled];
        await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal([AppEventName.Recordings], first);
        Assert.Equal(first, feature.Events.Signalled);
    }

    [Fact(DisplayName = "a process that stopped right after the rows were written leaves them waiting, and the list of disks says the disk is being moved off")]
    public async Task RowsWrittenBeforeAStopAreSeenInTheListOfDisks()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900), StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 1_100));

        await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);
        (_, JsonElement listed) = await feature.GetAsync("/api/storage/disks");

        Assert.Equal(
            """{"to":"shelf-a-0a1b2c3d","total":2,"done":0,"failed":0,"state":"moving","stopping":false}""",
            listed.Data().GetProperty("disks")[0].GetProperty("move").GetRawText());
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: recordings are not moved to the disk they leave, nor to a disk that is not in use; nothing is written")]
    public async Task RecordingsAreNotMovedToADiskThatCannotTakeThem()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Disks.Hold(StorageDiskFeature.Row(StorageDiskFeature.Attic, StorageDiskFeature.AtticFolder, inUse: false));
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));

        (HttpStatusCode same, JsonElement sameBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary", to = "primary" });
        (HttpStatusCode unused, JsonElement unusedBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { from = "primary", to = StorageDiskFeature.Attic.Value });

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (same, sameBody.Refusal()));
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (unused, unusedBody.Refusal()));
        Assert.Empty(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3 cannotBeUsed: recordings are not moved to a disk in use whose folder this process cannot see, whether a disk or ids are named, and are once the folder is seen again; nothing is written meanwhile")]
    public async Task RecordingsAreNotMovedToADiskTheAppCannotSee()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        MoveCandidate recorded = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        feature.Moves.Keep(recorded);
        feature.Sight.Hidden.Add(StorageDiskFeature.ShelfFolder);

        (HttpStatusCode everything, JsonElement everythingBody) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);
        (HttpStatusCode chosen, JsonElement chosenBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { recorded.Id.Wire }, to = StorageDiskFeature.Shelf.Value });

        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (everything, everythingBody.Refusal()));
        Assert.Equal((HttpStatusCode.Conflict, "cannotBeUsed"), (chosen, chosenBody.Refusal()));
        Assert.Empty(feature.Moves.Rows);

        feature.Sight.Hidden.Clear();
        (HttpStatusCode seen, _) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal(HttpStatusCode.Accepted, seen);
        Assert.Single(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3 noRoom: recordings that do not fit on the disk are not asked to move, and nothing is written")]
    public async Task RecordingsThatDoNotFitAreNotAskedToMove()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync(free: 1_500);
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900), StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 1_100));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal((HttpStatusCode.Conflict, "noRoom"), (status, body.Refusal()));
        Assert.Empty(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3 anotherTarget: a disk already being moved off to one disk is not asked to move to another")]
    public async Task ADiskBeingMovedOffIsNotAskedToMoveElsewhere()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        MoveCandidate leaving = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        feature.Moves.Keep(leaving, StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 700));
        feature.Moves.Hold(RecordingMove.Asked(leaving.Id, StorageDiskFeature.Primary, StorageDiskFeature.Attic, 900, StorageDiskFeature.Noon));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal((HttpStatusCode.Conflict, "anotherTarget"), (status, body.Refusal()));
        Assert.Single(feature.Moves.Rows);
    }

    [Theory(DisplayName = "1.5 beingDiscarded: a recording being thrown away is not asked to move, named itself or with its whole disk — 409, and no row is written")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordingBeingThrownAwayIsNotAskedToMove(bool wholeDisk)
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        MoveCandidate thrown = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        feature.Moves.Keep(thrown, StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 700));
        using IDisposable? held = feature.Disposals.Begin(thrown.Id);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            wholeDisk ? FromPrimaryToTheShelf : new { ids = new[] { thrown.Id.Wire }, to = StorageDiskFeature.Shelf.Value });

        Assert.Equal((HttpStatusCode.Conflict, "beingDiscarded"), (status, body.Refusal()));
        Assert.Empty(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3: a disk nobody knows, to move from or to, and a recording that is not there are 404")]
    public async Task AnUnknownDiskOrRecordingIs404()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (HttpStatusCode from, JsonElement fromBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { from = "nobody-knows", to = StorageDiskFeature.Shelf.Value });
        (HttpStatusCode to, JsonElement toBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary", to = "nobody-knows" });
        (HttpStatusCode notAName, JsonElement notANameBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { from = "primary", to = new string('x', 65) });
        (HttpStatusCode recording, JsonElement recordingBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { RecordingId.New().Wire }, to = StorageDiskFeature.Shelf.Value });

        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (from, fromBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (to, toBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (notAName, notANameBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchRecording"), (recording, recordingBody.Refusal()));
        Assert.Empty(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3: asking with neither a disk nor ids, with both, with no id, with more than 1000, with something that is not an id, or without where to is 400")]
    public async Task AnAskingThatNamesNothingOrTooMuchIs400()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        string to = StorageDiskFeature.Shelf.Value;
        string[] tooMany = [.. Enumerable.Range(0, 1001).Select(_ => RecordingId.New().Wire)];
        object[] bodies =
        [
            new { to },
            new { from = "primary", ids = new[] { RecordingId.New().Wire }, to },
            new { ids = Array.Empty<string>(), to },
            new { ids = tooMany, to },
            new { ids = new[] { "not-an-id" }, to },
            new { from = "primary" },
        ];
        List<HttpStatusCode> answered = [];

        foreach (object body in bodies)
        {
            answered.Add((await feature.SendAsync(HttpMethod.Post, Path, body)).Status);
        }

        Assert.All(answered, status => Assert.Equal(HttpStatusCode.BadRequest, status));
        Assert.Empty(feature.Moves.Rows);
    }

    [Fact(DisplayName = "9.3: a driver from before recordings were moved is 409 notSupported, one that refuses 502, and one that does not answer 503; no row is written")]
    public async Task ADriverThatCannotMoveLeavesNoRow()
    {
        await using var older = new StorageDiskFeature();
        await older.TheShelfIsInUseAsync();
        older.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));
        older.ADriverFromBeforeDisksWereFound();
        await using var refusing = new StorageDiskFeature();
        await refusing.TheShelfIsInUseAsync();
        refusing.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));
        refusing.TheDriverRefuses();
        await using var silent = new StorageDiskFeature();
        await silent.TheShelfIsInUseAsync();
        silent.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));
        silent.TheDriverDoesNotAnswer();

        (HttpStatusCode old, JsonElement oldBody) = await older.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);
        (HttpStatusCode refused, JsonElement refusedBody) = await refusing.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);
        (HttpStatusCode unanswered, JsonElement unansweredBody) = await silent.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf);

        Assert.Equal((HttpStatusCode.Conflict, "notSupported"), (old, oldBody.Refusal()));
        Assert.Equal((HttpStatusCode.BadGateway, "driverRefused"), (refused, refusedBody.Refusal()));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "driverUnreachable"), (unanswered, unansweredBody.Refusal()));
        Assert.Empty(older.Moves.Rows);
        Assert.Empty(refusing.Moves.Rows);
        Assert.Empty(silent.Moves.Rows);
    }

    [Fact(DisplayName = "nobody who has not signed in may ask for a move")]
    public async Task NobodyWhoHasNotSignedInMayAskForAMove()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, FromPrimaryToTheShelf, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(feature.Moves.Rows);
    }
}

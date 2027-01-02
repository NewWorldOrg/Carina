using System.Net;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Recordings;

namespace Carina.Api.Tests.Feature.Storage;

[Trait("Category", "Feature")]
public sealed class PlanRecordingMovesActionTests
{
    private const string Path = "/api/storage/moves/plan";

    [Fact(DisplayName = "9.3: moving everything on a disk is weighed against every other disk in use — how many recordings would go, how large they are, and how much room is short")]
    public async Task MovingEverythingOnADiskIsWeighedAgainstEveryOtherDiskInUse()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync(free: 1_500);
        feature.Moves.Keep(
            StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900),
            StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 1_100),
            StorageDiskFeature.Recorded(StorageDiskFeature.Shelf, 500));

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            """{"asked":2,"targets":[{"name":"shelf-a-0a1b2c3d","folder":"shelf-a","freeBytes":1500,"count":2,"bytes":2000,"shortBytes":500}]}""",
            body.Data().GetRawText());
    }

    [Fact(DisplayName = "9.3: a disk in use whose folder this process cannot see is not among the disks a move is weighed against")]
    public async Task ADiskTheAppCannotSeeIsNotWeighedAgainst()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));
        feature.Sight.Hidden.Add(StorageDiskFeature.ShelfFolder);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"asked":1,"targets":[]}""", body.Data().GetRawText());
    }

    [Fact(DisplayName = "9.3: moving chosen recordings is weighed against every disk in use, and a recording already on a disk is not counted for it")]
    public async Task MovingChosenRecordingsDoesNotCountTheOnesAlreadyThere()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        MoveCandidate onPrimary = StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900);
        MoveCandidate onTheShelf = StorageDiskFeature.Recorded(StorageDiskFeature.Shelf, 500);
        feature.Moves.Keep(onPrimary, onTheShelf);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { onPrimary.Id.Wire, onTheShelf.Id.Wire } });

        Assert.Equal((HttpStatusCode.OK, 2), (status, body.Data().GetProperty("asked").GetInt32()));
        Assert.Equal(
            [("primary", null, 1, 500L, 0L), (StorageDiskFeature.Shelf.Value, StorageDiskFeature.ShelfFolder, 1, 900L, 0L)],
            body.Data().GetProperty("targets").EnumerateArray()
                .Select(target => (
                    target.Text("name"),
                    target.Text("folder"),
                    target.GetProperty("count").GetInt32(),
                    target.GetProperty("bytes").GetInt64(),
                    target.GetProperty("shortBytes").GetInt64()))
                .OrderBy(target => target.Item1, StringComparer.Ordinal));
    }

    [Fact(DisplayName = "9.3: weighing a move writes nothing, however often it is asked")]
    public async Task WeighingAMoveWritesNothing()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        feature.Moves.Keep(StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 900));

        await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary" });
        await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary" });

        Assert.Empty(feature.Moves.Rows);
        Assert.Equal(0, feature.Moves.Turns);
    }

    [Fact(DisplayName = "9.3: a disk nobody knows and a recording that is not there are 404, each with which of the two it was")]
    public async Task AnUnknownDiskAndAnUnknownRecordingAre404()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();

        (HttpStatusCode disk, JsonElement diskBody) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "nobody-knows" });
        (HttpStatusCode recording, JsonElement recordingBody) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = new[] { RecordingId.New().Wire } });

        Assert.Equal((HttpStatusCode.NotFound, "noSuchDisk"), (disk, diskBody.Refusal()));
        Assert.Equal((HttpStatusCode.NotFound, "noSuchRecording"), (recording, recordingBody.Refusal()));
    }

    [Fact(DisplayName = "9.3: asking with neither a disk nor ids, with both, with no id, with more than 1000, or with something that is not an id is 400")]
    public async Task AnAskingThatNamesNothingOrTooMuchIs400()
    {
        await using var feature = new StorageDiskFeature();
        string[] tooMany = [.. Enumerable.Range(0, 1001).Select(_ => RecordingId.New().Wire)];
        object[] bodies =
        [
            new { },
            new { from = "primary", ids = new[] { RecordingId.New().Wire } },
            new { ids = Array.Empty<string>() },
            new { ids = tooMany },
            new { ids = new[] { "not-an-id" } },
            new { from = "  " },
        ];
        List<HttpStatusCode> answered = [];

        foreach (object body in bodies)
        {
            answered.Add((await feature.SendAsync(HttpMethod.Post, Path, body)).Status);
        }

        Assert.All(answered, status => Assert.Equal(HttpStatusCode.BadRequest, status));
    }

    [Fact(DisplayName = "9.3: a thousand ids are weighed, the most one asking may name")]
    public async Task AThousandIdsAreWeighed()
    {
        await using var feature = new StorageDiskFeature();
        await feature.TheShelfIsInUseAsync();
        MoveCandidate[] kept = [.. Enumerable.Range(0, 1000).Select(_ => StorageDiskFeature.Recorded(StorageDiskFeature.Primary, 10))];
        feature.Moves.Keep(kept);

        (HttpStatusCode status, JsonElement body) = await feature.SendAsync(
            HttpMethod.Post,
            Path,
            new { ids = kept.Select(recording => recording.Id.Wire) });

        Assert.Equal((HttpStatusCode.OK, 1000), (status, body.Data().GetProperty("asked").GetInt32()));
    }

    [Fact(DisplayName = "9.3: a driver from before recordings were moved is 409 notSupported, one that refuses 502, and one that does not answer 503")]
    public async Task ADriverThatCannotSayWhatIsFreeIsToldApart()
    {
        await using var older = new StorageDiskFeature();
        older.ADriverFromBeforeDisksWereFound();
        await using var refusing = new StorageDiskFeature();
        refusing.TheDriverRefuses();
        await using var silent = new StorageDiskFeature();
        silent.TheDriverDoesNotAnswer();

        (HttpStatusCode old, JsonElement oldBody) = await older.SendAsync(HttpMethod.Post, Path, new { from = "primary" });
        (HttpStatusCode refused, JsonElement refusedBody) = await refusing.SendAsync(HttpMethod.Post, Path, new { from = "primary" });
        (HttpStatusCode unanswered, JsonElement unansweredBody) = await silent.SendAsync(HttpMethod.Post, Path, new { from = "primary" });

        Assert.Equal((HttpStatusCode.Conflict, "notSupported"), (old, oldBody.Refusal()));
        Assert.Equal((HttpStatusCode.BadGateway, "driverRefused"), (refused, refusedBody.Refusal()));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "driverUnreachable"), (unanswered, unansweredBody.Refusal()));
    }

    [Fact(DisplayName = "nobody who has not signed in may weigh a move")]
    public async Task NobodyWhoHasNotSignedInMayWeighAMove()
    {
        await using var feature = new StorageDiskFeature();
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.SendAsync(HttpMethod.Post, Path, new { from = "primary" }, anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }
}

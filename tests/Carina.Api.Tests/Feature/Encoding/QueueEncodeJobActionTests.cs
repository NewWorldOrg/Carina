using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Encoding;

[Trait("Category", "Feature")]
public sealed class QueueEncodeJobActionTests
{
    [Fact(DisplayName = "a job queued by hand leaves one line naming the job and the recording and saying it was by request, and a refusal leaves none")]
    public async Task AJobQueuedByHandLeavesALine()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();

        await feature.PostAsync("/api/encoding/jobs", new { recordingId = recording.Id.Wire, destinationId = destination.Id.Value });
        await feature.PostAsync("/api/encoding/jobs", new { recordingId = recording.Id.Wire, destinationId = destination.Id.Value });

        SaidLine line = Assert.Single(feature.Heard.By<EncodeJobService>());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Contains("by request", line.Text, StringComparison.Ordinal);
        Assert.Equal((Assert.Single(feature.Jobs.Jobs).Id.Wire, recording.Id.Wire), (line.Only("Job"), line.Only("Recording")));
    }

    [Fact(DisplayName = "a recording that has ended is queued by hand and stands as queued on attempt 1")]
    public async Task ARecordingThatHasEndedIsQueuedByHand()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });
        JsonElement job = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal("queued", job.GetProperty("status").GetString());
        Assert.Equal(1, job.GetProperty("attempt").GetInt32());
        Assert.Equal(recording.Id.Wire, job.GetProperty("recordingId").GetString());
        Assert.Equal(profile.Id.Value, job.GetProperty("profileId").GetGuid());
        Assert.Equal("encodes", job.GetProperty("outputRoot").GetString());
        Assert.Equal(JsonValueKind.Null, job.GetProperty("route").ValueKind);
        Assert.Equal(JsonValueKind.Null, job.GetProperty("headway").ValueKind);
        Assert.Equal(JsonValueKind.Null, job.GetProperty("quietForSeconds").ValueKind);
        Assert.False(job.GetProperty("stalled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, job.GetProperty("failure").ValueKind);
        Assert.Equal(JsonValueKind.Null, job.GetProperty("timeline").ValueKind);
        Assert.Equal(EncodeJobStatus.Queued, Assert.Single(feature.Jobs.Jobs).Status);
    }

    [Fact(DisplayName = "a job is queued with what the settings say, whatever profile or destination the request names")]
    public async Task AJobIsQueuedWithWhatTheSettingsSay()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile usual = feature.Defined();
        EncodeProfile other = feature.Defined("Sharper");
        EncodeDestination destination = feature.Placed(usual);
        Recording recording = feature.Recorded();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            profileId = other.Id.Value,
            destinationId = Guid.NewGuid(),
        });

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(usual.Id.Value, body.GetProperty("data").GetProperty("profileId").GetGuid());
        Assert.Equal(destination.Id, Assert.Single(feature.Jobs.Jobs).DestinationId);
    }

    [Fact(DisplayName = "a job asked for with the recording alone is queued with the profile and the destination the settings say, written down when none stood")]
    public async Task AJobAskedForWithTheRecordingAloneIsQueued()
    {
        await using var feature = new EncodingFeature();
        Recording recording = feature.Recorded();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = recording.Id.Wire });

        EncodeProfile profile = Assert.Single(feature.Profiles.Profiles);
        EncodeDestination destination = Assert.Single(feature.Destinations.Destinations);
        EncodeJob job = Assert.Single(feature.Jobs.Jobs);
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(profile.Id.Value, body.GetProperty("data").GetProperty("profileId").GetGuid());
        Assert.Equal((profile.Id, destination.Id, EncodingFeature.Encodes), (job.ProfileId, job.DestinationId, job.OutputRoot));
        Assert.Equal(profile.Id, destination.DefaultProfileId);
    }

    [Fact(DisplayName = "a job asked for after the settings changed is queued with the profile written for the change")]
    public async Task AJobAskedForAfterTheSettingsChangedUsesTheProfileWrittenForTheChange()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile before = feature.Defined();
        feature.Placed(before);
        Recording recording = feature.Recorded();

        await feature.PutAsync("/api/encoding/settings", new { automatically = true, mostCores = 2, resolution = "hd" });
        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = recording.Id.Wire });

        EncodeProfile written = Assert.Single(feature.Profiles.Profiles, profile => !profile.IsRetired);
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.NotEqual(before.Id, written.Id);
        Assert.Equal(EncodeResolution.Hd, written.Resolution);
        Assert.Equal(written.Id.Value, body.GetProperty("data").GetProperty("profileId").GetGuid());
    }

    [Fact(DisplayName = "a process that holds no output root queues nothing and says there is nowhere to put an artefact")]
    public async Task AProcessThatHoldsNoOutputRootQueuesNothing()
    {
        await using var feature = new EncodingFeature(holdsARoot: false);
        Recording recording = feature.Recorded();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = recording.Id.Wire });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("nowhere to put an artefact", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(feature.Jobs.Jobs);
        Assert.Empty(feature.Profiles.Profiles);
    }

    [Fact(DisplayName = "a recording the ledger does not hold is not found, even by a process that holds no output root")]
    public async Task ARecordingTheLedgerDoesNotHoldIsNotFoundByAProcessThatHoldsNoOutputRoot()
    {
        await using var feature = new EncodingFeature(holdsARoot: false);

        (HttpStatusCode status, _) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = RecordingId.New().Wire });

        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact(DisplayName = "a request that is refused for its recording writes no profile and no destination")]
    public async Task ARequestRefusedForItsRecordingWritesNoRow()
    {
        await using var feature = new EncodingFeature();
        Recording writing = feature.Recorded(outcome: null);

        (HttpStatusCode missing, _) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = RecordingId.New().Wire });
        (HttpStatusCode unfinished, _) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = writing.Id.Wire });

        Assert.Equal(HttpStatusCode.NotFound, missing);
        Assert.Equal(HttpStatusCode.Conflict, unfinished);
        Assert.Empty(feature.Profiles.Profiles);
        Assert.Empty(feature.Destinations.Destinations);
    }

    [Fact(DisplayName = "settings that name a root this process no longer holds queue nothing, and no row is written for that root")]
    public async Task SettingsThatNameARootNoLongerHeldQueueNothing()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination gone = feature.Placed(feature.Defined(), new OutputRoot("gone"));
        Recording recording = feature.Recorded();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new { recordingId = recording.Id.Wire });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("nowhere to put an artefact", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(feature.Jobs.Jobs);
        Assert.Equal([gone], feature.Destinations.Destinations);
        Assert.False(gone.IsRetired);
    }

    [Fact]
    public async Task ARecordingTheLedgerDoesNotHoldIsNotQueued()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination destination = feature.Placed(feature.Defined());

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = RecordingId.New().Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("no recording", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(feature.Jobs.Jobs);
    }

    [Fact]
    public async Task ARecordingStillBeingWrittenIsNotQueued()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination destination = feature.Placed(feature.Defined());
        Recording recording = feature.Recorded(outcome: null);

        (HttpStatusCode status, _) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Empty(feature.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording that failed has nothing to encode")]
    public async Task ARecordingThatFailedIsNotQueued()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination destination = feature.Placed(feature.Defined());
        Recording recording = feature.Recorded(RecordingOutcome.Failed);

        (HttpStatusCode status, _) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Empty(feature.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording with a job waiting or running is not queued a second time")]
    public async Task ARecordingWithAJobUnderwayIsNotQueuedTwice()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        feature.Queued(recording, profile, destination);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("not queued twice", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Single(feature.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording already encoded with a profile is not encoded with it again, because the artefact would collide")]
    public async Task ARecordingAlreadyEncodedWithAProfileIsNotEncodedWithItAgain()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        EncodeJob done = feature.Queued(recording, profile, destination);
        done.Start(EncodingFeature.Noon.AddMinutes(-20));
        done.Name(EncodeFileName.Artefact(recording.Id, profile.Id));
        done.Complete(EncodingFeature.Noon.AddMinutes(-10));

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("already encoded", body.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a recording already encoded with one profile is not given a second artefact with another")]
    public async Task ARecordingAlreadyEncodedWithOneProfileIsNotGivenASecondArtefactWithAnother()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile first = feature.Defined();
        EncodeProfile another = feature.Defined("Smaller");
        EncodeDestination destination = feature.Placed(first);
        Recording recording = feature.Recorded();
        feature.Completed(recording, first, destination);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
            profileId = another.Id.Value,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("already encoded", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Single(feature.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording already encoded with a profile is encoded with it again when a person asks outright, and the new job says so")]
    public async Task ARecordingAlreadyEncodedIsEncodedAgainWhenAPersonAsksOutright()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        EncodeJob made = feature.Completed(recording, profile, destination);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
            makeItAgain = true,
        });

        EncodeJob queued = feature.Jobs.Jobs.Single(job => !job.Id.Equals(made.Id));

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(2, feature.Jobs.Jobs.Count);
        Assert.Equal(queued.Id.Value, body.GetProperty("data").GetProperty("id").GetGuid());
        Assert.True(queued.MakesItAgain);
        Assert.Equal(profile.Id, queued.ProfileId);
        Assert.Equal(EncodeJobStatus.Queued, queued.Status);
        Assert.Equal(EncodeJobStatus.Completed, made.Status);
        Assert.Equal(EncodeFileName.Artefact(recording.Id, profile.Id), made.ArtefactName);
        Assert.Null(made.NameGivenUpAt);
    }

    [Fact(DisplayName = "saying outright not to make it again is answered exactly as saying nothing is, so the refusal is what it always was")]
    public async Task SayingNotToMakeItAgainIsRefusedJustAsSayingNothingIs()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        feature.Completed(recording, profile, destination);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
            makeItAgain = false,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("already encoded", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Single(feature.Jobs.Jobs);
    }

    [Fact(DisplayName = "a recording whose job is still waiting is not queued a second time, even to be made again")]
    public async Task ARecordingWithAJobUnderwayIsNotMadeAgainEither()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        feature.Queued(recording, profile, destination);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
            makeItAgain = true,
        });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("not queued twice", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Single(feature.Jobs.Jobs);
    }

    [Fact(DisplayName = "a failed job comes back after a second attempt is queued, so a failure can be retried one recording at a time")]
    public async Task AFailedJobDoesNotStopTheRecordingBeingQueuedAgain()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        EncodeJob failed = feature.Queued(recording, profile, destination);
        failed.Start(EncodingFeature.Noon.AddMinutes(-20));
        failed.Fail(EncodeFailure.SourceMissing, "the recording file is not where the ledger says", EncodingFeature.Noon.AddMinutes(-10));

        (HttpStatusCode status, _) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(2, feature.Jobs.Jobs.Count);
    }

    [Theory]
    [InlineData("""{"destinationId":"0f8fad5b-d9cb-469f-a165-70867728950e"}""", "recordingId")]
    [InlineData("""{"recordingId":"not-an-id","destinationId":"0f8fad5b-d9cb-469f-a165-70867728950e"}""", "recordingId")]
    [InlineData("{}", "recordingId")]
    public async Task AJobAskedForWithoutNamingWhatItNeedsIsRefusedNamingTheField(string json, string field)
    {
        await using var feature = new EncodingFeature();
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await feature.Client.PostAsync(new Uri("/api/encoding/jobs", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the job surface takes one recording at a time and has no way in that takes a list")]
    public async Task TheJobSurfaceTakesOneRecordingAtATime()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination destination = feature.Placed(feature.Defined());
        Recording first = feature.Recorded();
        Recording second = feature.Recorded();
        string json = $$"""{"recordingId":["{{first.Id.Wire}}","{{second.Id.Wire}}"],"destinationId":"{{destination.Id.Value}}"}""";
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await feature.Client.PostAsync(new Uri("/api/encoding/jobs", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(feature.Jobs.Jobs);
    }

    [Fact]
    public async Task QueueingAJobByHandTellsTheScreensTheJobsMoved()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded();
        feature.Events.Signalled.Clear();

        await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = recording.Id.Wire,
            destinationId = destination.Id.Value,
        });

        Assert.Equal([AppEventName.EncodeJobs], feature.Events.Signalled);
    }

    [Fact]
    public async Task AJobThatWasRefusedTellsTheScreensNothing()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        feature.Events.Signalled.Clear();

        (HttpStatusCode status, _) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = RecordingId.New().Wire,
            destinationId = destination.Id.Value,
        });

        Assert.NotEqual(HttpStatusCode.Created, status);
        Assert.Empty(feature.Events.Signalled);
    }

    private static IEnumerable<JsonElement> Numbers(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property => Numbers(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Numbers),
        JsonValueKind.Number => [element],
        _ => [],
    };
}

using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Encoding;

[Trait("Category", "Feature")]
public sealed class CancelEncodeJobActionTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "calling a waiting job off leaves one line naming the job and where it stood")]
    public async Task CallingAWaitingJobOffLeavesALine()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);

        await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        SaidLine line = Assert.Single(feature.Heard.By<EncodeJobService>());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Contains("was called off while", line.Text, StringComparison.Ordinal);
        Assert.Equal((job.Id.Wire, nameof(EncodeJobStatus.Queued)), (line.Only("Job"), line.Only("Status")));
    }

    [Fact(DisplayName = "calling off a running job whose programme was stopped leaves one line at information with the process and what became of it")]
    public async Task CallingOffARunningJobWhoseProgrammeWasStoppedIsInformation()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);
        job.Start(EncodingFeature.Noon.AddMinutes(-20));
        job.Spawned(new RunningProgramme(4242, EncodingFeature.Noon.AddMinutes(-20)));

        await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        SaidLine line = Assert.Single(feature.Heard.By<EncodeJobService>());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal((job.Id.Wire, "4242", nameof(StrayFate.Stopped)), (line.Only("Job"), line.Only("Process"), line.Only("Fate")));
    }

    [Fact(DisplayName = "calling off a running job whose programme could not be stopped is an error saying it is still running and why, with what refused the signal, and the job is called off all the same")]
    public async Task CallingOffAJobWhoseProgrammeCouldNotBeStoppedIsAnError()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);
        job.Start(EncodingFeature.Noon.AddMinutes(-20));
        job.Spawned(new RunningProgramme(4242, EncodingFeature.Noon.AddMinutes(-20)));
        StrayStop refused = StrayStop.Refused(new InvalidOperationException("the signal was not let through"));
        feature.Strays.Said = refused;

        (HttpStatusCode status, _) = await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(EncodeJobStatus.Cancelled, job.Status);
        SaidLine line = Assert.Single(feature.Heard.By<EncodeJobService>());
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Contains("is still running", line.Text, StringComparison.Ordinal);
        Assert.Contains("the signal was not let through", line.Thrown, StringComparison.Ordinal);
        Assert.Equal((job.Id.Wire, "4242", refused.Why), (line.Only("Job"), line.Only("Process"), line.Only("Reason")));
    }

    [Fact(DisplayName = "calling a waiting job off is a person's act and is kept apart from a failure")]
    public async Task CallingAWaitingJobOffIsKeptApartFromAFailure()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("cancelled", body.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").GetProperty("failure").ValueKind);
        Assert.Equal(EncodeJobStatus.Cancelled, job.Status);
        Assert.Empty(feature.Strays.Stopped);
    }

    [Fact(DisplayName = "a job called off answers the codec its profile makes, and the encoder it ran on or none when it never ran")]
    public async Task AJobCalledOffAnswersItsCodecAndTheEncoderItRanOn()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob waiting = feature.Queued(feature.Recorded(), profile, destination);
        EncodeJob running = feature.Queued(feature.Recorded(), profile, destination);
        running.Start(EncodingFeature.Noon.AddMinutes(-20));
        running.Routed(new EncodeRoute(EncodeEncoder.Nvenc, EncodeEncoder.Nvenc, null));

        (_, JsonElement neverRan) = await feature.PostAsync($"/api/encoding/jobs/{waiting.Id.Value}/cancel");
        (_, JsonElement ran) = await feature.PostAsync($"/api/encoding/jobs/{running.Id.Value}/cancel");

        Assert.Equal("h264", neverRan.GetProperty("data").GetProperty("codec").GetString());
        Assert.Equal(JsonValueKind.Null, neverRan.GetProperty("data").GetProperty("encoder").ValueKind);
        Assert.Equal("h264", ran.GetProperty("data").GetProperty("codec").GetString());
        Assert.Equal("nvenc", ran.GetProperty("data").GetProperty("encoder").GetString());
    }

    [Fact(DisplayName = "calling a running job off writes the ledger first, then stops the programme written against it")]
    public async Task CallingARunningJobOffStopsTheProgrammeWrittenAgainstIt()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);
        job.Start(EncodingFeature.Noon.AddMinutes(-20));
        var programme = new RunningProgramme(4242, EncodingFeature.Noon.AddMinutes(-20));
        job.Spawned(programme);
        EncodeJobStatus? statusWhenStopped = null;
        feature.Jobs.WhenSaving = saved => statusWhenStopped ??= saved.Status;

        (HttpStatusCode status, _) = await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(EncodeJobStatus.Cancelled, statusWhenStopped);
        Assert.Equal([programme], feature.Strays.Stopped);
        Assert.Null(job.Programme);
    }

    [Fact]
    public async Task AJobThatAlreadyEndedCannotBeCalledOff()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);
        job.Start(EncodingFeature.Noon.AddMinutes(-20));
        job.Fail(EncodeFailure.TimedOut, "no headway", EncodingFeature.Noon.AddMinutes(-10));

        (HttpStatusCode status, _) = await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");
        (HttpStatusCode unknown, _) = await feature.PostAsync($"/api/encoding/jobs/{Guid.NewGuid()}/cancel");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(EncodeJobStatus.Failed, job.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknown);
    }

    [Fact]
    public async Task CallingAJobOffTellsTheScreensTheJobsMoved()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob job = feature.Queued(feature.Recorded(), profile, destination);
        feature.Events.Signalled.Clear();

        await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        Assert.Equal([AppEventName.EncodeJobs], feature.Events.Signalled);
    }

    [Theory(DisplayName = "calling a running job off leaves the result of the recording it was made from as it was")]
    [InlineData(RecordingOutcome.Complete)]
    [InlineData(RecordingOutcome.Failed)]
    public async Task CallingARunningJobOffLeavesTheRecordingsResultAsItWas(RecordingOutcome outcome)
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        Recording recording = feature.Recorded(outcome);
        EncodeJob job = feature.Queued(recording, profile, destination);
        job.Start(EncodingFeature.Noon.AddMinutes(-20));
        job.Spawned(new RunningProgramme(4242, EncodingFeature.Noon.AddMinutes(-20)));
        string before = WhatItSays((await feature.Recordings.FindAsync(recording.Id, Cancel))!);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync($"/api/encoding/jobs/{job.Id.Value}/cancel");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("cancelled", body.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(before, WhatItSays((await feature.Recordings.FindAsync(recording.Id, Cancel))!));
    }

    private static IEnumerable<JsonElement> Numbers(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property => Numbers(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Numbers),
        JsonValueKind.Number => [element],
        _ => [],
    };

    private static string WhatItSays(Recording recording)
        => JsonSerializer.Serialize(new
        {
            recording.Outcome,
            recording.OutcomeDetail,
            recording.FileSizeObserved,
            recording.ObservedAt,
            recording.StoppedAtActual,
            recording.AbortedAt,
            recording.WrittenDurationMs,
            recording.ExpectedWindowEnd,
            recording.PromisedWindowEnd,
        });
}

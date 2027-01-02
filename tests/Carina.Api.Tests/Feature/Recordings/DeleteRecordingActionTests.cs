using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Auth;
using Carina.Domain.Captions;
using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Domain.Viewing;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Net.Http.Headers;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Recordings;

[Trait("Category", "Feature")]
public sealed class DeleteRecordingActionTests
{
    private const string RecordingIdTextDescription =
        "A recording is named by the thirty-two hexadecimal digits the ledger holds, without separators.";

    private static readonly DateTime Noon = new(2026, 9, 16, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ADeletionGivenUpOnIsWrittenAsAWarningWithTheRecordingAndHowLongItWasGiven()
    {
        await using var feature = new RecordingFeature(null, TimeSpan.FromMilliseconds(50));
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.NeverFinishes = true;

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        SaidLine line = Assert.Single(feature.Heard.By<RecordingService>());

        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(held.Id.Wire, line.Only("Recording"));
        Assert.Equal(TimeSpan.FromMilliseconds(50).ToString(), line.Only("Limit"));
        Assert.Contains("given up on", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletionThatWasRefusedIsWrittenOnceAsAWarningWithTheRecordingTheFaultAndWhatWasSaid()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.DriverRefused, "it declares no such thing");

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        SaidLine line = Assert.Single(feature.Heard.By<RecordingService>());

        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(held.Id.Wire, line.Only("Recording"));
        Assert.Equal(nameof(ErasureFault.DriverRefused), line.Only("Fault"));
        Assert.Equal("it declares no such thing", line.Only("Note"));
        Assert.Contains("stays in the ledger", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletionTheDriverCouldNotBeReachedForCarriesWhatWasThrownOnItsWarning()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        IOException thrown = new("the socket was not there");
        feature.Eraser.Answer = RecordingErasure.Refused(
            ErasureFault.DriverUnreachable,
            "the driver did not answer",
            cause: thrown);

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        SaidLine line = Assert.Single(feature.Heard.By<RecordingService>());

        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains(thrown.Message, line.Thrown, StringComparison.Ordinal);
        Assert.Contains(nameof(IOException), line.Thrown, StringComparison.Ordinal);
        Assert.Equal(nameof(ErasureFault.DriverUnreachable), line.Only("Fault"));
    }

    [Fact]
    public async Task ADeletionThatWentThroughWritesNoWarningOfItsOwn()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Empty(feature.Heard.By<RecordingService>());
    }

    [Theory]
    [InlineData("DELETE", "/api/recordings")]
    [InlineData("DELETE", "/api/recordings/{0}/stop")]
    [InlineData("DELETE", "/api/recordings/{0}/thumbnail")]
    [InlineData("DELETE", "/api/recordings/integrity/run")]
    public async Task TheOnlyPlaceThisDomainDeletesFromIsTheOneRecordingAPersonNamed(string method, string path)
    {
        await using var feature = new RecordingFeature();
        Recording recording = feature.Held();

        using HttpResponseMessage response = await SendingAsync(feature, method, path, recording);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public async Task TheLedgerCheckIsNotSomethingTheOneDeletingRouteCanBeTalkedIntoThrowingAway()
    {
        await using var feature = new RecordingFeature();
        Recording recording = feature.Held();

        using HttpResponseMessage response = await SendingAsync(
            feature,
            "DELETE",
            "/api/recordings/integrity",
            recording);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(feature.Recordings.Recordings);
        Assert.Empty(feature.Eraser.Asked);
    }

    [Fact]
    public async Task TheOneRecordingAPersonNamedIsReachedByDeleteRatherThanRefusedAsAMethod()
    {
        await using var feature = new RecordingFeature();
        Recording recording = feature.Held();

        using HttpResponseMessage response = await SendingAsync(
            feature,
            "DELETE",
            "/api/recordings/{0}",
            recording);

        Assert.NotEqual(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendingAsync(
        RecordingFeature feature,
        string method,
        string path,
        Recording recording)
    {
        using var asking = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(
                string.Format(System.Globalization.CultureInfo.InvariantCulture, path, recording.Id.Wire),
                UriKind.Relative));
        using var empty = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

        asking.Content = empty;

        return await feature.Client.SendAsync(asking);
    }

    [Fact]
    public async Task ARecordingThatHasEndedIsThrownAwayAndIsGoneFromTheLedger()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Erased(2);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("status").GetBoolean());
        Assert.Equal(held.Id.Wire, body.GetProperty("data").GetProperty("recordingId").GetString());
        Assert.Equal(2, body.GetProperty("data").GetProperty("filesRemoved").GetInt32());
        Assert.Equal([held.Id], feature.Eraser.Asked);
        Assert.Empty(feature.Recordings.Recordings);

        (HttpStatusCode after, _) = await feature.GetAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.NotFound, after);
    }

    [Fact]
    public async Task ARecordingStillBeingWrittenIsRefusedAndNothingOfItIsTouched()
    {
        await using var feature = new RecordingFeature();
        Recording writing = feature.Held();

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{writing.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Equal("stillRecording", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Empty(feature.Eraser.Asked);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Theory(DisplayName = "BR-LS-001: a recording that is over and was not concluded because its disk does not answer is refused with rootOutOfReach, and one still waiting to be concluded from a file that can be read with stillRecording")]
    [InlineData(true, "rootOutOfReach")]
    [InlineData(false, "stillRecording")]
    public async Task ARecordingOverOnADiskThatIsAwayIsRefusedForItsDisk(bool away, string refusal)
    {
        await using RecordingFeature feature = new();
        Recording over = feature.Held();
        feature.Clock.Now = over.ExpectedWindowEnd + Recording.WindingUp;
        feature.Weigher.Answer = away ? FileWeighing.Unanswered : FileWeighing.Of(1_000);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{over.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(refusal, body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Empty(feature.Eraser.Asked);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ARecordingWithAnEncodeWaitingOrRunningIsRefusedAndNothingOfItIsTouched()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Encodes.UnderWay = true;

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Equal("beingEncoded", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Empty(feature.Eraser.Asked);
        Assert.Empty(feature.Encodes.Asked);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Theory(DisplayName = "7.4: a recording whose copy to another disk is under way, or whose row was switched, is refused with beingMoved and nothing of it is touched")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordingBeingMovedIsRefusedAndNothingOfItIsTouched(bool switched)
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        RecordingMove copying = RecordingMove
            .Asked(held.Id, held.OutputRoot, new OutputRoot("shelf-a-0a1b2c3d"), held.FileSizeObserved, RecordingFeature.Noon)
            .Begun(RecordingFeature.Noon);
        feature.Moves.Hold(switched ? copying.InPlace(RecordingFeature.Noon) : copying);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Equal("beingMoved", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Empty(feature.Eraser.Asked);
        Assert.Single(feature.Recordings.Recordings);
        Assert.Single(feature.Moves.Rows);
    }

    [Theory(DisplayName = "1.5: a recording a move took up while its file was being taken away keeps its row — 409 beingMoved, whether the move is still under way or has carried the recording to another disk")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordingAMoveTookUpWhileItsFileWasTakenAwayKeepsItsRow(bool carried)
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        OutputRoot shelf = new("shelf-a-0a1b2c3d");
        RecordingMove switched = RecordingMove
            .Asked(held.Id, held.OutputRoot, shelf, held.FileSizeObserved, RecordingFeature.Noon)
            .Begun(RecordingFeature.Noon)
            .InPlace(RecordingFeature.Noon);
        feature.Eraser.WhenErasing = () =>
        {
            feature.Moves.Hold(carried ? switched.Finished(RecordingFeature.Noon) : switched);
            feature.Recordings.Recordings.Single().MovedTo(shelf);
        };

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("beingMoved", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Equal(shelf, Assert.Single(feature.Recordings.Recordings).OutputRoot);
    }

    [Fact(DisplayName = "1.5: a recording is being thrown away from before its file is asked for until the answer is given, and not after")]
    public async Task ARecordingIsBeingThrownAwayWhileItsFileIsTakenAway()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        bool? whileErasing = null;
        feature.Eraser.WhenErasing = () => whileErasing = feature.Disposals.IsUnderWay(held.Id);

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(whileErasing);
        Assert.False(feature.Disposals.IsUnderWay(held.Id));
    }

    [Fact(DisplayName = "1.5: a recording whose throwing away failed is no longer being thrown away, so it may be asked to move or be thrown away again")]
    public async Task ARecordingWhoseThrowingAwayFailedIsNoLongerBeingThrownAway()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.RootOutOfReach, "The disk is not attached.");

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.NotEqual(HttpStatusCode.OK, status);
        Assert.False(feature.Disposals.IsUnderWay(held.Id));
    }

    [Fact(DisplayName = "7.4: a recording still waiting to be moved is thrown away from the disk it is on, and its waiting row is gone before its file is asked for")]
    public async Task ARecordingWaitingToBeMovedIsThrownAwayAndItsRowGoesFirst()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Moves.Hold(RecordingMove.Asked(
            held.Id,
            held.OutputRoot,
            new OutputRoot("shelf-a-0a1b2c3d"),
            held.FileSizeObserved,
            RecordingFeature.Noon));
        int rowsWhenTheFileWasAskedFor = -1;
        feature.Eraser.WhenErasing = () => rowsWhenTheFileWasAskedFor = feature.Moves.Rows.Count;

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, rowsWhenTheFileWasAskedFor);
        Assert.Equal([held.Id], feature.Eraser.Asked);
    }

    [Fact]
    public async Task AnEncodeQueuedWhileTheFileWasBeingTakenAwayKeepsTheRowAndItsEncodes()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Encodes.UnderWayWhenAsked = () => feature.Eraser.Asked.Count > 0;

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("beingEncoded", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Equal([held.Id], feature.Eraser.Asked);
        Assert.Empty(feature.Encodes.Asked);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task WhatItsEncodesLeftLeavesTheDiskWhileTheRowIsStillThereAndIsCounted()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Erased(2);
        feature.Encodes.Answer = new EncodesErased(3, []);
        int rowsWhenAsked = -1;
        feature.Encodes.WhenErasing = () => rowsWhenAsked = feature.Recordings.Recordings.Count;

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(5, body.GetProperty("data").GetProperty("filesRemoved").GetInt32());
        Assert.Equal([held.Id], feature.Encodes.Asked);
        Assert.Equal(1, rowsWhenAsked);
        Assert.Empty(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task AnEncodeLeftOnTheDiskKeepsTheRowBecauseTheRowIsWhatSaysTheJobIsUnfinished()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Encodes.Answer = new EncodesErased(0, [EncodeFileName.Artefact(held.Id, EncodeProfileId.New())]);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("filesLeftBehind", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Recordings.Recordings);

        feature.Encodes.Answer = new EncodesErased(1, []);

        (HttpStatusCode again, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Empty(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ARecordingWhoseFileStayedOnTheDiskAsksNothingOfItsEncodes()
    {
        await using RecordingFeature feature = new();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.FileLeftBehind, "permission denied");

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Empty(feature.Encodes.Asked);
    }

    [Fact]
    public async Task ARecordingNobodyEverWroteDownIsAnAbsenceRatherThanARefusal()
    {
        await using var feature = new RecordingFeature();

        (HttpStatusCode status, JsonElement body) =
            await feature.DeleteAsync($"/api/recordings/{RecordingId.New().Wire}");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("noSuchRecording", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Empty(feature.Eraser.Asked);
    }

    [Theory]
    [InlineData("not-a-recording")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("00000000000000000000000000000000")]
    public async Task SomethingThatIsNotARecordingIdIsRefusedBeforeAnythingIsRead(string id)
    {
        await using var feature = new RecordingFeature();
        feature.Held();

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{id}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(RecordingIdTextDescription, body.GetProperty("message").GetString());
        Assert.DoesNotContain(id, body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Empty(feature.Eraser.Asked);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ARootThatCannotBeReachedRefusesTheDeletionAndLeavesTheRowWhereItIs()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.RootOutOfReach, "the mount has gone");

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("rootOutOfReach", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Recordings.Recordings);

        (HttpStatusCode after, _) = await feature.GetAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, after);
    }

    [Fact]
    public async Task AFileLeftBehindKeepsTheRowBecauseTheRowIsWhatSaysTheJobIsUnfinished()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.FileLeftBehind, "permission denied");

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("filesLeftBehind", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Recordings.Recordings);

        feature.Eraser.Answer = RecordingErasure.Erased(1);

        (HttpStatusCode again, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Empty(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ADeletionThatLeftFilesOnTheDiskMarksTheRowTheListShowsUntilALaterOneTakesEverything()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording held = EndedAfterTwentyMinutes(feature);
        disk.Holding(held);
        disk.Holding(RecordingId.New());
        disk.Driver.StandingInForTheDriver = (_, _) => DriverCall<RecordingErasedDto>.Refused(
            new DriverProblem(SessionRefusalTitles.FileLeftBehind, ["permission denied"]));

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("filesLeftBehind", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.True(File.Exists(disk.RecordingAt(held.Id)));

        (HttpStatusCode listed, JsonElement shelf) = await feature.GetAsync("/api/recordings");
        JsonElement row = Assert.Single(shelf.GetProperty("data").GetProperty("items").EnumerateArray());
        JsonElement mark = row.GetProperty("unfinishedDeletion");

        Assert.Equal(HttpStatusCode.OK, listed);
        Assert.Equal(held.Id.Wire, row.GetProperty("id").GetString());
        Assert.Equal(RecordingFeature.Noon.AddMinutes(30), mark.GetProperty("leftBehindAt").GetDateTime());
        Assert.Equal(2, mark.GetProperty("filesLeft").GetInt32());

        (_, JsonElement detail) = await feature.GetAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(
            2,
            detail.GetProperty("data").GetProperty("recording").GetProperty("unfinishedDeletion")
                .GetProperty("filesLeft").GetInt32());

        disk.Driver.StandingInForTheDriver = disk.TakeItOffTheDisk;

        (HttpStatusCode again, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");
        (_, JsonElement emptied) = await feature.GetAsync("/api/recordings");

        Assert.Equal(HttpStatusCode.OK, again);
        Assert.False(File.Exists(disk.RecordingAt(held.Id)));
        Assert.Empty(emptied.GetProperty("data").GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task ADeletionRefusedBeforeAnythingWasTouchedLeavesNoMark()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.RootOutOfReach, "the mount has gone");
        feature.Events.Signalled.Clear();

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Null(Assert.Single(feature.Recordings.Recordings).LeftBehindAt);
        Assert.Empty(feature.Events.Signalled);
    }

    [Fact]
    public async Task MarkingWhatADeletionLeftBehindTellsTheScreensTheRecordingsMoved()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.FileLeftBehind, "permission denied", 1);
        feature.Events.Signalled.Clear();

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal([AppEventName.Recordings], feature.Events.Signalled);
        Assert.Equal(1, Assert.Single(feature.Recordings.Recordings).FilesLeftBehind);
    }

    [Fact]
    public async Task OnlyOneDeletionRunsAtATimeAndTheOneWaitingIsToldWhichIsUnderway()
    {
        await using var feature = new RecordingFeature();
        Recording first = EndedAfterTwentyMinutes(feature);
        Recording second = EndedAfterTwentyMinutes(feature);
        TaskCompletionSource underway = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource refused = new(TaskCreationOptions.RunContinuationsAsynchronously);

        feature.Eraser.WhenErasing = () =>
        {
            underway.TrySetResult();
            refused.Task.Wait();
        };

        Task<(HttpStatusCode Status, JsonElement Body)> running =
            feature.DeleteAsync($"/api/recordings/{first.Id.Wire}");

        await underway.Task;

        feature.Eraser.WhenErasing = null;

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{second.Id.Wire}");

        refused.SetResult();

        Assert.Equal(HttpStatusCode.OK, (await running).Status);
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("oneIsAlreadyBeingDiscarded", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Contains(first.Id.Wire, body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal([first.Id], feature.Eraser.Asked);
    }

    [Fact]
    public async Task ADeletionThatFinishedLetsTheNextOneRun()
    {
        await using var feature = new RecordingFeature();
        Recording first = EndedAfterTwentyMinutes(feature);
        Recording second = EndedAfterTwentyMinutes(feature);

        Assert.Equal(HttpStatusCode.OK, (await feature.DeleteAsync($"/api/recordings/{first.Id.Wire}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await feature.DeleteAsync($"/api/recordings/{second.Id.Wire}")).Status);
        Assert.Equal([first.Id, second.Id], feature.Eraser.Asked);
    }

    [Fact]
    public async Task ARefusedDeletionStillLetsTheNextOneRun()
    {
        await using var feature = new RecordingFeature();
        Recording first = EndedAfterTwentyMinutes(feature);
        Recording second = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Refused(ErasureFault.FileLeftBehind, "permission denied");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (await feature.DeleteAsync($"/api/recordings/{first.Id.Wire}")).Status);

        feature.Eraser.Answer = RecordingErasure.Erased(1);

        Assert.Equal(HttpStatusCode.OK, (await feature.DeleteAsync($"/api/recordings/{second.Id.Wire}")).Status);
    }

    [Fact]
    public async Task TheFileAndThePictureBothLeaveTheDiskAndTheRowGoesLast()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording held = EndedAfterTwentyMinutes(feature);
        disk.Holding(held);
        disk.Holding(RecordingId.New());

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(File.Exists(disk.RecordingAt(held.Id)));
        Assert.False(File.Exists(disk.PictureAt(held.Id)));
        Assert.Empty(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ARecordingStillBeingWrittenKeepsItsFileOnTheDisk()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording writing = feature.Held();
        disk.Holding(writing);

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{writing.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.True(File.Exists(disk.RecordingAt(writing.Id)));
        Assert.True(File.Exists(disk.PictureAt(writing.Id)));
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ARootHoldingNoFileAtAllIsTakenForALostMountAndTheDeletionIsRefused()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording held = EndedAfterTwentyMinutes(feature);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("rootOutOfReach", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact(DisplayName = "a failed recording that never had a file is thrown away from a root everything else was moved off, and is not while the ledger holds there a recording with a file")]
    public async Task ARecordingWithoutAFileIsThrownAwayFromARootTheLedgerExpectsNothingOn()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording never = feature.Held();
        never.FailOnAFullDisk(null, RecordingFeature.Noon.AddMinutes(20));
        Recording another = EndedAfterTwentyMinutes(feature);
        feature.Moves.Keep(On("bulk", never, null), On("bulk", another, 1_000_000));

        (HttpStatusCode whileOneIsExpected, JsonElement refused) = await feature.DeleteAsync($"/api/recordings/{never.Id.Wire}");
        feature.Moves.Keep(On("shelf-a-0a1b2c3d", another, 1_000_000));
        (HttpStatusCode onceMovedOff, _) = await feature.DeleteAsync($"/api/recordings/{never.Id.Wire}");

        Assert.Equal(
            (HttpStatusCode.Conflict, "rootOutOfReach"),
            (whileOneIsExpected, refused.GetProperty("data").GetProperty("refusal").GetString()));
        Assert.Equal(HttpStatusCode.OK, onceMovedOff);
        Assert.Equal(another.Id, Assert.Single(feature.Recordings.Recordings).Id);
    }

    [Fact]
    public async Task ADeletionStillGoingWhenTheTimeIsUpIsGivenUpOnAndTheRowStaysWhereItIs()
    {
        await using var feature = new RecordingFeature(null, TimeSpan.FromMilliseconds(50));
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.NeverFinishes = true;

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("tookTooLong", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ADeletionGivenUpOnStillLetsTheNextOneRun()
    {
        await using var feature = new RecordingFeature(null, TimeSpan.FromMilliseconds(50));
        Recording first = EndedAfterTwentyMinutes(feature);
        Recording second = EndedAfterTwentyMinutes(feature);
        feature.Eraser.NeverFinishes = true;

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await feature.DeleteAsync($"/api/recordings/{first.Id.Wire}")).Status);

        feature.Eraser.NeverFinishes = false;

        Assert.Equal(HttpStatusCode.OK, (await feature.DeleteAsync($"/api/recordings/{second.Id.Wire}")).Status);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ADeleteCarryingNoBodyReachesTheEndpointWithoutNamingAContentType()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);

        using var asking = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri($"/api/recordings/{held.Id.Wire}", UriKind.Relative));
        using HttpResponseMessage response = await feature.Client.SendAsync(asking);

        Assert.Null(asking.Content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ADeleteThatNamesNoOriginIsRefusedBecauseThatIsWhatStandsInForTheContentType()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Client.DefaultRequestHeaders.Remove(HeaderNames.Origin);

        using var asking = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri($"/api/recordings/{held.Id.Wire}", UriKind.Relative));
        using HttpResponseMessage response = await feature.Client.SendAsync(asking);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(feature.Eraser.Asked);
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ADeleteCarryingABodyThatIsNotJsonIsStillRefused()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);

        using var asking = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri($"/api/recordings/{held.Id.Wire}", UriKind.Relative))
        {
            Content = new StringContent("anything=1", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        using HttpResponseMessage response = await feature.Client.SendAsync(asking);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(feature.Eraser.Asked);
    }

    [Fact]
    public async Task ADriverThatDidNotAnswerIsNotADriverThatRefused()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording held = EndedAfterTwentyMinutes(feature);
        disk.Holding(held);
        disk.Holding(RecordingId.New());
        disk.Driver.StandingInForTheDriver = null;
        disk.Driver.Answer = DriverCall<RecordingErasedDto>.Unreachable("the socket was not there");

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("driverUnreachable", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.True(File.Exists(disk.RecordingAt(held.Id)));
        Assert.True(File.Exists(disk.PictureAt(held.Id)));
        Assert.Single(feature.Recordings.Recordings);
    }

    [Fact]
    public async Task ADriverThatRefusedIsNotADriverThatDidNotAnswer()
    {
        using var disk = new ErasableDisk();
        await using var feature = new RecordingFeature(disk.Eraser);
        Recording held = EndedAfterTwentyMinutes(feature);
        disk.Holding(held);
        disk.Holding(RecordingId.New());
        disk.Driver.StandingInForTheDriver = null;
        disk.Driver.Answer = DriverCall<RecordingErasedDto>.Refused(
            new DriverProblem(SessionRefusalTitles.CapabilityMissing, ["it declares no such thing"]));

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal(HttpStatusCode.BadGateway, status);
        Assert.Equal("driverRefused", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.True(File.Exists(disk.RecordingAt(held.Id)));
        Assert.Single(feature.Recordings.Recordings);
    }

    private static MoveCandidate On(string disk, Recording recording, long? bytes)
        => new(
            recording.Id,
            new OutputRoot(disk),
            bytes,
            false,
            recording.ExpectedWindowStart,
            recording.ExpectedWindowEnd);

    private static Recording EndedAfterTwentyMinutes(RecordingFeature feature)
    {
        Recording held = feature.Held();

        held.Abort(RecordingFeature.Noon.AddMinutes(20));
        held.Settle(RecordingOutcome.Complete, 1_000_000, RecordingFeature.Noon.AddMinutes(20));

        return held;
    }

    private sealed class ErasableDisk : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("carina-delete-").FullName;

        private readonly string gallery = Directory.CreateTempSubdirectory("carina-delete-pictures-").FullName;

        public ErasableDisk()
        {
            Driver = new ErasingDriverClient { StandingInForTheDriver = TakeItOffTheDisk };
            Eraser = new DriverRecordingFileEraser(
                Driver,
                new LocalRecordingFileSurvey(
                    new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(new OutputRoot("bulk"), root)] }),
                    new BoundedDiskReads(TimeProvider.System),
                    NullLogger<LocalRecordingFileSurvey>.Instance),
                new ThumbnailSettings { WrittenTo = gallery },
                new CaptionSettings(),
                NullLogger<DriverRecordingFileEraser>.Instance);
        }

        public ErasingDriverClient Driver { get; }

        public IRecordingFileEraser Eraser { get; }

        public string RecordingAt(RecordingId id) => Path.Combine(root, RecordingFile.Of(id.Wire));

        public DriverCall<RecordingErasedDto> TakeItOffTheDisk(string recordingId, string outputRoot)
        {
            if (Directory.GetFiles(root).Length is 0)
            {
                return DriverCall<RecordingErasedDto>.Refused(
                    new DriverProblem(
                        SessionRefusalTitles.OutputUnavailable,
                        ["the root holds no file at all, which is what a lost mount looks like"]));
            }

            string held = Path.Combine(root, RecordingFile.Of(recordingId));
            bool wasThere = File.Exists(held);

            File.Delete(held);

            return DriverCall<RecordingErasedDto>.Reached(
                new RecordingErasedDto { RecordingId = recordingId, FileRemoved = wasThere });
        }

        public string PictureAt(RecordingId id) => Path.Combine(gallery, id.Wire + ThumbnailJob.Extension);

        public void Holding(Recording recording) => Holding(recording.Id);

        public void Holding(RecordingId id)
        {
            File.WriteAllBytes(RecordingAt(id), new byte[188]);
            File.WriteAllBytes(PictureAt(id), new byte[16]);
        }

        public void Dispose()
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(gallery, recursive: true);
        }
    }

    [Fact]
    public async Task ThrowingARecordingAwayTellsTheScreensTheRecordingsAndTheQualityLedgerMoved()
    {
        await using var feature = new RecordingFeature();
        Recording held = EndedAfterTwentyMinutes(feature);
        feature.Eraser.Answer = RecordingErasure.Erased(2);
        feature.Events.Signalled.Clear();

        await feature.DeleteAsync($"/api/recordings/{held.Id.Wire}");

        Assert.Equal([AppEventName.Recordings, AppEventName.Quality], feature.Events.Signalled);
    }

    [Fact]
    public async Task ARecordingThatWasNotThrownAwayTellsTheScreensNothing()
    {
        await using var feature = new RecordingFeature();
        Recording writing = feature.Held();
        feature.Events.Signalled.Clear();

        await feature.DeleteAsync($"/api/recordings/{writing.Id.Wire}");

        Assert.Empty(feature.Events.Signalled);
    }

    [Fact(DisplayName = "throwing a recording away leaves nobody's place in it")]
    public async Task ThrowingARecordingAwayLeavesNobodysPlaceInIt()
    {
        await using var feature = new RecordingFeature();
        Recording thrown = Settled(feature, 4_101);
        Recording left = Settled(feature, 4_102);

        feature.Positions.Positions.Add(PlaybackPosition.Reached(
            thrown.Id,
            new Subject("someone"),
            TimeSpan.FromSeconds(60),
            Noon));
        feature.Positions.Positions.Add(PlaybackPosition.Reached(
            thrown.Id,
            new Subject("someone else"),
            TimeSpan.FromSeconds(90),
            Noon));
        feature.Positions.Positions.Add(PlaybackPosition.Reached(
            left.Id,
            new Subject("someone"),
            TimeSpan.FromSeconds(30),
            Noon));
        feature.Eraser.Answer = RecordingErasure.Erased(1);

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/recordings/{thrown.Id.Wire}");

        Assert.Equal(HttpStatusCode.OK, status);

        PlaybackPosition only = Assert.Single(feature.Positions.Positions);

        Assert.Equal(left.Id, only.RecordingId);
    }

    private static Recording Settled(RecordingFeature feature, int eventId = 4_001)
    {
        Recording held = feature.Held(eventId: eventId);

        held.Wrote(TimeSpan.FromMinutes(30));
        held.Abort(RecordingFeature.Noon.AddMinutes(30));
        held.Settle(RecordingOutcome.Complete, 4_000, RecordingFeature.Noon.AddMinutes(30));

        return held;
    }
}

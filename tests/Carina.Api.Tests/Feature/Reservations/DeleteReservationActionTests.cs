using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Reservations;

[Trait("Category", "Feature")]
public sealed class DeleteReservationActionTests
{
    private const string ReservationIdTextDescription =
        "A reservation is named by a UUID, and never by one that is all zeroes.";

    [Fact]
    public async Task AReservationThrownAwayByHandIsWrittenWithItsIdentifierAndARefusedOneIsNot()
    {
        await using var feature = new ReservationFeature();
        Reservation cancelled = feature.Booked(4001, state: ReservationState.Cancelled);
        Reservation standing = feature.Booked(4002, serviceId: 1032);

        await feature.DeleteAsync($"/api/reservations/{cancelled.Id.Value}");
        await feature.DeleteAsync($"/api/reservations/{standing.Id.Value}");

        SaidLine line = Assert.Single(feature.Heard.By<ReservationService>());

        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(cancelled.Id.Value.ToString(), line.Only("Reservation"));
        Assert.Contains("thrown away by hand", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AReservationThatWasCancelledIsThrownAwayAndIsGoneFromTheLedger()
    {
        await using var feature = new ReservationFeature();
        Reservation cancelled = feature.Booked(4001, state: ReservationState.Cancelled);
        Reservation beside = feature.Booked(4002, state: ReservationState.Cancelled);

        (HttpStatusCode status, JsonElement body) =
            await feature.DeleteAsync($"/api/reservations/{cancelled.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("status").GetBoolean());
        Assert.Equal(
            cancelled.Id.Value,
            body.GetProperty("data").GetProperty("reservationId").GetGuid());
        Assert.Equal([beside.Id], [.. feature.Reservations.Held.Select(reservation => reservation.Id)]);

        (HttpStatusCode after, _) = await feature.GetAsync($"/api/reservations/{cancelled.Id.Value}");

        Assert.Equal(HttpStatusCode.NotFound, after);
    }

    [Theory]
    [InlineData(ReservationState.Cancelled)]
    [InlineData(ReservationState.Missed)]
    public async Task AReservationNothingIsWaitingOnIsThrownAwayWhileItsBroadcastIsStillAhead(
        ReservationState state)
    {
        await using var feature = new ReservationFeature();
        Reservation standing = feature.Booked(4001, state: state);

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/reservations/{standing.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(feature.Reservations.Held);
    }

    [Theory]
    [InlineData(ReservationState.Scheduled)]
    [InlineData(ReservationState.Conflict)]
    public async Task AReservationStillToBeRecordedIsRefusedAndKept(ReservationState state)
    {
        await using var feature = new ReservationFeature();
        Reservation standing = feature.Booked(4001, state: state);

        (HttpStatusCode status, JsonElement body) =
            await feature.DeleteAsync($"/api/reservations/{standing.Id.Value}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("stillToBeRecorded", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Reservations.Held);

        (HttpStatusCode after, _) = await feature.GetAsync($"/api/reservations/{standing.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, after);
    }

    [Theory]
    [InlineData(ReservationState.Scheduled)]
    [InlineData(ReservationState.Conflict)]
    public async Task AReservationNothingWillEverRecordNowIsThrownAwayThoughItStillStands(ReservationState state)
    {
        await using var feature = new ReservationFeature();
        Reservation over = feature.Booked(4001, startsAt: ReservationFeature.Noon.AddHours(-3), state: state);

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/reservations/{over.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(feature.Reservations.Held);
    }

    [Fact]
    public async Task CancellingItFirstIsWhatTurnsAStandingReservationIntoOneToThrowAway()
    {
        await using var feature = new ReservationFeature();
        feature.Announced(4001);
        Reservation standing = feature.Booked(4001);

        (HttpStatusCode refused, _) = await feature.DeleteAsync($"/api/reservations/{standing.Id.Value}");

        Assert.Equal(HttpStatusCode.Conflict, refused);

        (HttpStatusCode cancelled, _) =
            await feature.PostAsync($"/api/reservations/{standing.Id.Value}/cancel");

        Assert.Equal(HttpStatusCode.OK, cancelled);

        (HttpStatusCode thrown, _) = await feature.DeleteAsync($"/api/reservations/{standing.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, thrown);
        Assert.Empty(feature.Reservations.Held);
    }

    [Fact]
    public async Task AReservationThatFailedIsThrownAwayWhenSomebodyAsksForThatOne()
    {
        await using var feature = new ReservationFeature();
        Reservation failed = feature.Booked(
            4001,
            state: ReservationState.Scheduled,
            startedAt: ReservationFeature.Noon,
            outcome: RecordingOutcome.Failed);

        (HttpStatusCode status, _) = await feature.DeleteAsync($"/api/reservations/{failed.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(feature.Reservations.Held);
    }

    [Fact]
    public async Task AReservationARecordingCameOfIsRefusedUntilThatRecordingIsThrownAway()
    {
        await using var feature = new ReservationFeature();
        Reservation recorded = feature.Booked(
            4001,
            startedAt: ReservationFeature.Noon,
            outcome: RecordingOutcome.Complete);
        feature.Reservations.RecordingCameOf(recorded);

        (HttpStatusCode status, JsonElement body) =
            await feature.DeleteAsync($"/api/reservations/{recorded.Id.Value}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Equal("recordingCameOfIt", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Equal(
            recorded.Id.Value,
            body.GetProperty("data").GetProperty("reservationId").GetGuid());
        Assert.Single(feature.Reservations.Held);

        feature.Reservations.RecordingThrownAwayFrom(recorded);

        (HttpStatusCode again, _) = await feature.DeleteAsync($"/api/reservations/{recorded.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Empty(feature.Reservations.Held);
    }

    [Fact]
    public async Task AReservationTakenUpBeforeItsRecordingIsWrittenDownIsRefused()
    {
        await using var feature = new ReservationFeature();
        Reservation claimed = feature.Booked(4001, startedAt: ReservationFeature.Noon);

        (HttpStatusCode status, JsonElement body) =
            await feature.DeleteAsync($"/api/reservations/{claimed.Id.Value}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("turningIntoARecording", body.GetProperty("data").GetProperty("refusal").GetString());
        Assert.Single(feature.Reservations.Held);
    }

    [Fact]
    public async Task AReservationNobodyEverMadeIsAnAbsenceRatherThanARefusal()
    {
        await using var feature = new ReservationFeature();

        (HttpStatusCode status, JsonElement body) =
            await feature.DeleteAsync($"/api/reservations/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("noSuchReservation", body.GetProperty("data").GetProperty("refusal").GetString());
    }

    [Fact]
    public async Task AReservationIsNeverNamedByAnIdentifierThatIsAllZeroes()
    {
        await using var feature = new ReservationFeature();
        Reservation standing = feature.Booked(4001, state: ReservationState.Cancelled);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/reservations/{Guid.Empty}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(ReservationIdTextDescription, body.GetProperty("message").GetString());
        Assert.Equal([standing.Id], [.. feature.Reservations.Held.Select(reservation => reservation.Id)]);
    }

    [Fact]
    public async Task SomethingThatIsNotAUuidNeverReachesTheEndpointAtAll()
    {
        await using var feature = new ReservationFeature();
        feature.Booked(4001, state: ReservationState.Cancelled);

        (HttpStatusCode status, _) = await feature.DeleteAsync("/api/reservations/not-a-reservation");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Single(feature.Reservations.Held);
    }

    [Fact]
    public async Task ADeleteCarryingNoBodyReachesTheEndpointWithoutNamingAContentType()
    {
        await using var feature = new ReservationFeature();
        Reservation cancelled = feature.Booked(4001, state: ReservationState.Cancelled);

        using var asking = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri($"/api/reservations/{cancelled.Id.Value}", UriKind.Relative));
        using HttpResponseMessage response = await feature.Client.SendAsync(asking);

        Assert.Null(asking.Content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ADeleteThatNamesNoOriginIsRefusedBecauseThatIsWhatStandsInForTheContentType()
    {
        await using var feature = new ReservationFeature();
        Reservation cancelled = feature.Booked(4001, state: ReservationState.Cancelled);
        feature.Client.DefaultRequestHeaders.Remove(HeaderNames.Origin);

        using var asking = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri($"/api/reservations/{cancelled.Id.Value}", UriKind.Relative));
        using HttpResponseMessage response = await feature.Client.SendAsync(asking);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Single(feature.Reservations.Held);
    }

    [Fact]
    public async Task ADeleteCarryingABodyThatIsNotJsonIsStillRefused()
    {
        await using var feature = new ReservationFeature();
        Reservation cancelled = feature.Booked(4001, state: ReservationState.Cancelled);

        using var asking = new HttpRequestMessage(
            HttpMethod.Delete,
            new Uri($"/api/reservations/{cancelled.Id.Value}", UriKind.Relative))
        {
            Content = new StringContent("anything=1", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        using HttpResponseMessage response = await feature.Client.SendAsync(asking);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Single(feature.Reservations.Held);
    }

    [Fact]
    public async Task TheSurfaceTheScreenGeneratesFromDescribesTheDeleteAndEveryWayItIsRefused()
    {
        await using var factory = new TestingWebApplicationFactory();
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode discard = document["paths"]!["/api/reservations/{id}"]!["delete"]!;

        Assert.Equal("deleteReservation", discard["operationId"]!.GetValue<string>());
        Assert.Equal(
            ["200", "400", "401", "404", "409", "500"],
            discard["responses"]!.AsObject().Select(response => response.Key).Order(StringComparer.Ordinal));

        string[] refusals = [
            .. document["components"]!["schemas"]!["ReservationFailure"]!["enum"]!
                .AsArray()
                .Select(value => value!.GetValue<string>()),
        ];

        Assert.Contains("recordingCameOfIt", refusals, StringComparer.Ordinal);
        Assert.Contains("turningIntoARecording", refusals, StringComparer.Ordinal);
        Assert.Contains("stillToBeRecorded", refusals, StringComparer.Ordinal);
    }

    [Fact]
    public async Task ThrowingAReservationAwayTellsTheScreensTheReservationsMoved()
    {
        await using var feature = new ReservationFeature();
        Reservation cancelled = feature.Booked(4001, state: ReservationState.Cancelled);
        feature.Events.Signalled.Clear();

        await feature.DeleteAsync($"/api/reservations/{cancelled.Id.Value}");

        Assert.Equal([AppEventName.Reservations], feature.Events.Signalled);
    }

    [Fact]
    public async Task AReservationThatWasNotThrownAwayTellsTheScreensNothing()
    {
        await using var feature = new ReservationFeature();
        Reservation standing = feature.Booked(4001, state: ReservationState.Scheduled);
        feature.Events.Signalled.Clear();

        await feature.DeleteAsync($"/api/reservations/{standing.Id.Value}");

        Assert.Empty(feature.Events.Signalled);
    }
}

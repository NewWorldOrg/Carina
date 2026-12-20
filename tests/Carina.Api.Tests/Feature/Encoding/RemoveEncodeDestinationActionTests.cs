using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Encoding;

[Trait("Category", "Feature")]
public sealed class RemoveEncodeDestinationActionTests
{
    [Fact(DisplayName = "taking a destination away leaves one line naming it and whether it was deleted or retired")]
    public async Task TakingADestinationAwayLeavesALine()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination leaving = feature.Placed(profile);
        feature.Placed(profile);
        feature.Completed(feature.Recorded(), profile, leaving);

        await feature.DeleteAsync($"/api/encoding/destinations/{leaving.Id.Value}");

        SaidLine line = Assert.Single(feature.Heard.By<EncodeDestinationService>());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal((leaving.Id.Wire, nameof(EncodeRemoval.Retired)), (line.Only("Destination"), line.Only("Removal")));
    }

    [Fact(DisplayName = "BR-ED2-015: a retired destination takes no new job, and the next one goes to the destination still offered")]
    public async Task ARetiredDestinationTakesNoNewJob()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination leaving = feature.Placed(profile);
        EncodeDestination staying = feature.Placed(profile);
        feature.Completed(feature.Recorded(), profile, leaving);
        Recording next = feature.Recorded();

        (HttpStatusCode retired, JsonElement removal) = await feature.DeleteAsync($"/api/encoding/destinations/{leaving.Id.Value}");
        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/encoding/jobs", new
        {
            recordingId = next.Id.Wire,
            destinationId = leaving.Id.Value,
        });

        Assert.Equal(HttpStatusCode.OK, retired);
        Assert.Equal("retired", removal.GetProperty("data").GetProperty("removal").GetString());
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(next.Id.Wire, body.GetProperty("data").GetProperty("recordingId").GetString());
        Assert.Equal(staying.Id, Assert.Single(feature.Jobs.Jobs, job => job.RecordingId.Equals(next.Id)).DestinationId);
    }

    [Fact(DisplayName = "the last destination left is not removed, because a machine with nowhere to write encodes nothing")]
    public async Task TheLastDestinationLeftIsNotRemoved()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination only = feature.Placed(profile);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/encoding/destinations/{only.Id.Value}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("only one left", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Single(feature.Destinations.Destinations);
    }

    [Fact(DisplayName = "a destination no job names is gone from the ledger when it is removed")]
    public async Task ADestinationNoJobNamesIsGoneWhenItIsRemoved()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        feature.Placed(profile);
        EncodeDestination spare = feature.Placed(profile);

        (HttpStatusCode status, JsonElement body) = await feature.DeleteAsync($"/api/encoding/destinations/{spare.Id.Value}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("deleted", body.GetProperty("data").GetProperty("removal").GetString());
        Assert.DoesNotContain(spare, feature.Destinations.Destinations);
    }

    [Fact(DisplayName = "a definition nobody defined answers that it is not there")]
    public async Task ADefinitionNobodyDefinedIsNotThere()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode removed, _) = await feature.DeleteAsync($"/api/encoding/destinations/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, removed);
    }

    [Fact(DisplayName = "an id of nothing but zeroes names no definition")]
    public async Task AnIdOfNothingButZeroesNamesNoDefinition()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode removed, _) = await feature.DeleteAsync($"/api/encoding/destinations/{Guid.Empty}");

        Assert.Equal(HttpStatusCode.BadRequest, removed);
    }
}

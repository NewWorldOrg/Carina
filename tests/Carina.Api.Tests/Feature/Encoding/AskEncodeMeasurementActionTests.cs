using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Domain.Encodings;

namespace Carina.Api.Tests.Feature.Encoding;

[Trait("Category", "Feature")]
public sealed class AskEncodeMeasurementActionTests
{
    private const string Path = "/api/encoding/measurement";

    [Fact(DisplayName = "asking for a measured quality to be measured again is accepted, written down, and answered as waiting with the last result still shown")]
    public async Task AskingAgainIsAcceptedAndWrittenDown()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        EncodeQualityMeasurement measured = feature.Measured(23);

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync(Path);
        JsonElement quality = body.GetProperty("data").GetProperty("quality");

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("waiting", quality.GetProperty("state").GetString());
        Assert.Equal(measured.MeasuredAt, quality.GetProperty("measuredAt").GetDateTime());
        Assert.Equal(
            [EncodeQualityOutcome.Measured, EncodeQualityOutcome.Asked],
            feature.Measurements.Measurements.Select(each => each.Outcome));
        Assert.Equal(feature.OnTheCard(), feature.Measurements.Measurements[^1].Case);
        Assert.Equal(0, feature.Programme.Ran);
    }

    [Fact(DisplayName = "asking twice, or asking for one that already waits, is accepted and writes nothing more")]
    public async Task AskingTwiceWritesNothingMore()
    {
        await using var asked = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        await using var never = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        asked.Measured(23);

        await asked.PostAsync(Path);
        (HttpStatusCode again, _) = await asked.PostAsync(Path);
        (HttpStatusCode unmeasured, JsonElement body) = await never.PostAsync(Path);

        Assert.Equal(HttpStatusCode.Accepted, again);
        Assert.Equal(2, asked.Measurements.Measurements.Count);
        Assert.Equal(HttpStatusCode.Accepted, unmeasured);
        Assert.Empty(never.Measurements.Measurements);
        Assert.Equal("waiting", body.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
    }

    [Fact(DisplayName = "a failure that would wait a day is tried again once it is asked for")]
    public async Task AFailureIsTriedAgainOnceAskedFor()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measurements.Measurements.Add(
            EncodeQualityMeasurement.Failed(feature.OnTheCard(), EncodingFeature.Noon.AddHours(-1), EncodeQualityReason.ProgrammeFailed));

        (_, JsonElement before) = await feature.GetAsync("/api/encoding/settings");
        (HttpStatusCode status, JsonElement after) = await feature.PostAsync(Path);

        Assert.Equal("failed", before.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.Equal("waiting", after.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
    }

    [Fact(DisplayName = "settings the processor encodes have nothing to measure, and asking is refused as a conflict that says so")]
    public async Task SettingsTheProcessorEncodesAreRefused()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync(Path);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(EncodeAutoRunService.NothingToMeasure, body.GetProperty("message").GetString());
        Assert.Empty(feature.Measurements.Measurements);
    }

    [Fact(DisplayName = "asking touches no profile and no settings row")]
    public async Task AskingTouchesNoProfile()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measured(23);

        await feature.PostAsync(Path);

        Assert.Empty(feature.Profiles.Profiles);
        Assert.Empty(feature.Destinations.Destinations);
    }

    [Fact(DisplayName = "nobody who has not signed in may ask")]
    public async Task NobodyWhoHasNotSignedInMayAsk()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        using HttpClient anonymous = feature.Anonymous();

        (HttpStatusCode status, _) = await feature.PostAsync(Path, client: anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Empty(feature.Measurements.Measurements);
    }
}

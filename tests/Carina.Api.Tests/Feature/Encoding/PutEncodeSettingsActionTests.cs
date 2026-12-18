using System.Net;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Encoding;

[Trait("Category", "Feature")]
public sealed class PutEncodeSettingsActionTests
{
    [Fact(DisplayName = "settling the auto-run leaves one line saying whether it is on and over how many cores, and a refusal leaves none")]
    public async Task SettlingTheAutoRunLeavesALine()
    {
        await using var feature = new EncodingFeature();

        await feature.PutAsync("/api/encoding/settings", new { automatically = false, mostCores = 4 });
        await feature.PutAsync("/api/encoding/settings", new { automatically = true, mostCores = 0 });

        SaidLine line = Assert.Single(feature.Heard.By<EncodeAutoRunService>());
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(("off", "4"), (line.Only("Switch"), line.Only("Cores")));
    }

    [Fact(DisplayName = "settling the auto-run writes one row, answers it as settled, and signals")]
    public async Task SettlingTheAutoRunWritesOneRowAndSignals()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = false, mostCores = 4 });
        (_, JsonElement read) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(data.GetProperty("automatically").GetBoolean());
        Assert.Equal(4, data.GetProperty("mostCores").GetInt32());
        Assert.True(data.GetProperty("stored").GetBoolean());
        Assert.Equal(EncodingFeature.Noon, data.GetProperty("updatedAt").GetDateTime());
        Assert.Equal(4, read.GetProperty("data").GetProperty("mostCores").GetInt32());
        Assert.Equal(1, feature.AutoRun.Saves);
        Assert.Contains(AppEventName.EncodeJobs, feature.Events.Signalled);
    }

    [Fact(DisplayName = "turning the auto-run off stops making jobs, and leaves the one already running alone")]
    public async Task TurningTheAutoRunOffLeavesTheJobAlreadyRunningAlone()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        EncodeDestination destination = feature.Placed(profile);
        EncodeJob running = feature.Queued(feature.Recorded(), profile, destination);
        running.Start(EncodingFeature.Noon.AddMinutes(-20));
        EncodeJob waiting = feature.Queued(feature.Recorded(), profile, destination);

        (HttpStatusCode status, _) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = false, mostCores = 2 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(EncodeJobStatus.Running, running.Status);
        Assert.Equal(EncodeJobStatus.Queued, waiting.Status);
        Assert.Empty(feature.Jobs.Moves);
        Assert.Empty(feature.Strays.Stopped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(7)]
    public async Task ACapOutsideWhatThisMachineHasIsRefusedNamingTheField(int mostCores)
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = true, mostCores });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("mostCores", body.GetProperty("message").GetString()!, StringComparison.Ordinal);
        Assert.Equal(0, feature.AutoRun.Saves);
    }

    [Theory]
    [InlineData("""{"mostCores":2}""", "automatically")]
    [InlineData("""{"automatically":true}""", "mostCores")]
    [InlineData("{}", "automatically")]
    public async Task SettlingHalfOfItIsRefusedNamingWhatIsMissing(string json, string named)
    {
        await using var feature = new EncodingFeature();
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await feature.Client.PutAsync(
            new Uri("/api/encoding/settings", UriKind.Relative),
            content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(named, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, feature.AutoRun.Saves);
    }

    [Fact(DisplayName = "settling the set answers it, keeps it in the row, and writes the profile and the destination that say the same, the destination naming the profile")]
    public async Task SettlingTheSetWritesTheRowsThatSayTheSame()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PutAsync("/api/encoding/settings", new
        {
            automatically = true,
            mostCores = 2,
            codec = "h264",
            encoder = "software",
            resolution = "hd",
            deinterlace = "leave",
            outputRoot = "encodes",
        });
        JsonElement data = body.GetProperty("data");

        EncodeProfile profile = Assert.Single(feature.Profiles.Profiles);
        EncodeDestination destination = Assert.Single(feature.Destinations.Destinations);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            ("h264", "software", "hd", "leave", "encodes"),
            (
                data.GetProperty("codec").GetString(),
                data.GetProperty("encoder").GetString(),
                data.GetProperty("resolution").GetString(),
                data.GetProperty("deinterlace").GetString(),
                data.GetProperty("outputRoot").GetString()));
        Assert.Equal((EncodeCodec.H264, EncodeResolution.Hd, Deinterlace.Leave), (profile.Codec, profile.Resolution, profile.Deinterlace));
        Assert.Equal((EncodingFeature.Encodes, profile.Id), (destination.OutputRoot, destination.DefaultProfileId));
        Assert.Equal("settled", data.GetProperty("whereArtefactsGo").GetString());
    }

    [Fact(DisplayName = "BR-ED2-015: changing the set retires the profile that stood and writes a new one carrying its quality, and a job queued before still names the old one")]
    public async Task ChangingTheSetRetiresTheProfileThatStood()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile before = feature.Defined();
        EncodeDestination destination = feature.Placed(before);
        EncodeJob earlier = feature.Queued(feature.Recorded(), before, destination);

        (_, JsonElement body) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = true, mostCores = 2, deinterlace = "everyField" });

        EncodeProfile written = Assert.Single(feature.Profiles.Profiles, profile => !profile.IsRetired);
        Assert.True(before.IsRetired);
        Assert.Equal(before.Id, earlier.ProfileId);
        Assert.Equal(Deinterlace.EveryField, written.Deinterlace);
        Assert.Equal((before.SoftwareRateControl, before.VaapiRateControl), (written.SoftwareRateControl, written.VaapiRateControl));
        Assert.Equal(22, body.GetProperty("data").GetProperty("rateFactor").GetInt32());
        Assert.Equal(written.Id, Assert.Single(feature.Destinations.Destinations, each => !each.IsRetired).DefaultProfileId);
    }

    [Fact(DisplayName = "settling the same set twice writes its profile and its destination once")]
    public async Task SettlingTheSameSetTwiceWritesItsRowsOnce()
    {
        await using var feature = new EncodingFeature();
        var asked = new { automatically = true, mostCores = 2, resolution = "fullHd" };

        await feature.PutAsync("/api/encoding/settings", asked);
        await feature.PutAsync("/api/encoding/settings", asked);

        Assert.Single(feature.Profiles.Profiles);
        Assert.Single(feature.Destinations.Destinations);
    }

    [Fact(DisplayName = "settling the switch and the cores alone, as before, leaves the set as it stood")]
    public async Task SettlingTheSwitchAndTheCoresAloneLeavesTheSetAsItStood()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile profile = feature.Defined();
        feature.Placed(profile);

        (HttpStatusCode status, JsonElement body) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = false, mostCores = 3 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("everyFrame", body.GetProperty("data").GetProperty("deinterlace").GetString());
        Assert.Same(profile, Assert.Single(feature.Profiles.Profiles));
        Assert.False(profile.IsRetired);
    }

    [Theory(DisplayName = "a set this machine cannot make is refused naming the field, and nothing is kept")]
    [InlineData("""{"automatically":true,"mostCores":2,"codec":"h265"}""", "codec")]
    [InlineData("""{"automatically":true,"mostCores":2,"encoder":"nvenc"}""", "encoder")]
    [InlineData("""{"automatically":true,"mostCores":2,"outputRoot":"elsewhere"}""", "outputRoot")]
    [InlineData("""{"automatically":true,"mostCores":2,"outputRoot":"../encodes"}""", "outputRoot")]
    public async Task ASetThisMachineCannotMakeIsRefused(string json, string named)
    {
        await using var feature = new EncodingFeature();
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await feature.Client.PutAsync(new Uri("/api/encoding/settings", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(named + ":", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, feature.AutoRun.Saves);
        Assert.Empty(feature.Profiles.Profiles);
        Assert.Empty(feature.Destinations.Destinations);
    }

    [Theory(DisplayName = "a value that is none of those named is refused")]
    [InlineData("""{"automatically":true,"mostCores":2,"codec":"av1"}""")]
    [InlineData("""{"automatically":true,"mostCores":2,"encoder":"quicksync"}""")]
    [InlineData("""{"automatically":true,"mostCores":2,"resolution":"4k"}""")]
    [InlineData("""{"automatically":true,"mostCores":2,"deinterlace":"weave"}""")]
    public async Task AValueThatIsNoneOfThoseNamedIsRefused(string json)
    {
        await using var feature = new EncodingFeature();
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await feature.Client.PutAsync(new Uri("/api/encoding/settings", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, feature.AutoRun.Saves);
    }

    [Fact(DisplayName = "settling without naming a root, while the settings name one this process no longer holds, keeps the choices and writes no row for that root")]
    public async Task SettlingWithoutARootWhileTheSettingsNameOneNoLongerHeldWritesNoRow()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination gone = feature.Placed(feature.Defined(), new OutputRoot("gone"));

        (HttpStatusCode status, JsonElement body) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = true, mostCores = 2, resolution = "hd" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("hd", body.GetProperty("data").GetProperty("resolution").GetString());
        Assert.Equal("nothingIsDefined", body.GetProperty("data").GetProperty("whereArtefactsGo").GetString());
        Assert.Equal([gone], feature.Destinations.Destinations);
        Assert.Single(feature.Profiles.Profiles);
    }

    [Fact(DisplayName = "choosing a root this process holds, after the settings named one it no longer holds, gives artefacts somewhere to go again")]
    public async Task ChoosingAHeldRootAfterOneNoLongerHeldSettlesWhereArtefactsGo()
    {
        await using var feature = new EncodingFeature();
        EncodeDestination gone = feature.Placed(feature.Defined(), new OutputRoot("gone"));

        (HttpStatusCode status, JsonElement body) = await feature.PutAsync(
            "/api/encoding/settings",
            new { automatically = true, mostCores = 2, outputRoot = "encodes" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("settled", body.GetProperty("data").GetProperty("whereArtefactsGo").GetString());
        Assert.True(gone.IsRetired);
        Assert.Equal(EncodingFeature.Encodes, feature.Destinations.Destinations.Single(each => !each.IsRetired).OutputRoot);
    }

    [Fact(DisplayName = "the encoder chosen in the settings is the one the next run asks for")]
    public async Task TheEncoderChosenIsTheOneTheNextRunAsksFor()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);

        await feature.PutAsync("/api/encoding/settings", new { automatically = true, mostCores = 2, encoder = "software" });

        await using AsyncServiceScope scope = feature.Built.Services.CreateAsyncScope();
        EncodeAutoRunStanding standing = await scope.ServiceProvider.GetRequiredService<IEncodeAutoRunReader>().ReadAsync(CancellationToken.None);
        Assert.Equal(EncodeEncoderChoice.Software, standing.Encoder);
        Assert.Equal(EncodeEncoder.Software, standing.Asks(EncodeEncoder.Vaapi, feature.Machine));
    }
}

using System.Net;
using System.Text.Json;

using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;

namespace Carina.Api.Tests.Feature.Encoding;

[Trait("Category", "Feature")]
public sealed class GetEncodeSettingsActionTests
{
    [Fact(DisplayName = "a machine nobody has settled answers what it was deployed with, and says nobody settled it")]
    public async Task AMachineNobodyHasSettledAnswersWhatItWasDeployedWith()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(data.GetProperty("automatically").GetBoolean());
        Assert.Equal(2, data.GetProperty("mostCores").GetInt32());
        Assert.Equal(6, data.GetProperty("coresThisMachineHas").GetInt32());
        Assert.False(data.GetProperty("stored").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("updatedAt").ValueKind);
    }

    [Fact(DisplayName = "what the auto-run takes is stated, and it is what ended with a file")]
    public async Task WhatTheAutoRunTakesIsStated()
    {
        await using var feature = new EncodingFeature();

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");

        Assert.Equal(
            ["complete", "truncated"],
            body.GetProperty("data").GetProperty("subject").EnumerateArray().Select(each => each.GetString()));
    }

    [Fact(DisplayName = "settings that name a root this process no longer holds answer that root and say an artefact has nowhere to go")]
    public async Task SettingsThatNameARootNoLongerHeldSayAnArtefactHasNowhereToGo()
    {
        await using var feature = new EncodingFeature();
        feature.Placed(feature.Defined(), new OutputRoot("gone"));

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");

        Assert.Equal("nothingIsDefined", body.GetProperty("data").GetProperty("whereArtefactsGo").GetString());
        Assert.Equal("gone", body.GetProperty("data").GetProperty("outputRoot").GetString());
    }

    [Fact(DisplayName = "a machine that holds a root says where an artefact goes is settled before any row is written, and a process holding none says nothing is defined")]
    public async Task WhereAnArtefactGoesFollowsTheRootTheSetResolvesTo()
    {
        await using var nowhere = new EncodingFeature(holdsARoot: false);
        await using var unwritten = new EncodingFeature();
        await using var written = new EncodingFeature();
        written.Placed(written.Defined());

        (_, JsonElement undefined) = await nowhere.GetAsync("/api/encoding/settings");
        (_, JsonElement fresh) = await unwritten.GetAsync("/api/encoding/settings");
        (_, JsonElement settled) = await written.PutAsync("/api/encoding/settings", new { automatically = true, mostCores = 2 });

        Assert.Equal("nothingIsDefined", undefined.GetProperty("data").GetProperty("whereArtefactsGo").GetString());
        Assert.Equal(JsonValueKind.Null, undefined.GetProperty("data").GetProperty("outputRoot").ValueKind);
        Assert.Equal("settled", fresh.GetProperty("data").GetProperty("whereArtefactsGo").GetString());
        Assert.Equal("encodes", fresh.GetProperty("data").GetProperty("outputRoot").GetString());
        Assert.Empty(unwritten.Destinations.Destinations);
        Assert.Equal("settled", settled.GetProperty("data").GetProperty("whereArtefactsGo").GetString());
    }

    [Fact(DisplayName = "a machine nobody has settled answers the set it would encode with: the defaults, the encoder left to the machine, and the first root it holds")]
    public async Task AMachineNobodyHasSettledAnswersTheSetItWouldEncodeWith()
    {
        await using var feature = new EncodingFeature();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("h264", data.GetProperty("codec").GetString());
        Assert.Equal("auto", data.GetProperty("encoder").GetString());
        Assert.Equal("asSource", data.GetProperty("resolution").GetString());
        Assert.Equal("everyField", data.GetProperty("deinterlace").GetString());
        Assert.Equal("encodes", data.GetProperty("outputRoot").GetString());
        Assert.Equal(20, data.GetProperty("rateFactor").GetInt32());
        Assert.Equal(26, data.GetProperty("quantiser").GetInt32());
        Assert.Empty(feature.Profiles.Profiles);
        Assert.Empty(feature.Destinations.Destinations);
        Assert.Equal(0, feature.AutoRun.Saves);
    }

    [Fact(DisplayName = "a machine with a profile and a destination from before answers what those say, with the quality that profile carries")]
    public async Task AMachineWithRowsFromBeforeAnswersWhatThoseSay()
    {
        await using var feature = new EncodingFeature();
        feature.Placed(feature.Defined());

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal("h264", data.GetProperty("codec").GetString());
        Assert.Equal("everyFrame", data.GetProperty("deinterlace").GetString());
        Assert.Equal("encodes", data.GetProperty("outputRoot").GetString());
        Assert.Equal(22, data.GetProperty("rateFactor").GetInt32());
        Assert.Equal(24, data.GetProperty("quantiser").GetInt32());
    }

    [Fact(DisplayName = "what can be chosen is what this machine makes: its codecs, its encoders with the codecs each makes, and the roots this process holds")]
    public async Task WhatCanBeChosenIsWhatThisMachineMakes()
    {
        await using var feature = new EncodingFeature();

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement choices = body.GetProperty("data").GetProperty("choices");

        Assert.Equal(["h264"], choices.GetProperty("codecs").EnumerateArray().Select(each => each.GetString()));
        Assert.Equal(
            ["auto", "software", "vaapi"],
            choices.GetProperty("encoders").EnumerateArray().Select(each => each.GetProperty("encoder").GetString()));
        Assert.All(
            choices.GetProperty("encoders").EnumerateArray(),
            each => Assert.Equal(["h264"], each.GetProperty("codecs").EnumerateArray().Select(codec => codec.GetString())));
        Assert.Equal(["encodes"], choices.GetProperty("outputRoots").EnumerateArray().Select(each => each.GetString()));
    }

    [Fact(DisplayName = "a machine without a usable card offers no card encoder, and a process holding no root offers none and answers no root")]
    public async Task AMachineWithoutACardAndWithoutARootOffersNeither()
    {
        await using var feature = new EncodingFeature(
            can: MachineCapabilities.Of(CardStanding.NodeMissing, [Faculty.EncodeH264OnTheProcessor], "no render node"),
            holdsARoot: false);

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal(
            ["auto", "software"],
            data.GetProperty("choices").GetProperty("encoders").EnumerateArray().Select(each => each.GetProperty("encoder").GetString()));
        Assert.Empty(data.GetProperty("choices").GetProperty("outputRoots").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("outputRoot").ValueKind);
    }
}

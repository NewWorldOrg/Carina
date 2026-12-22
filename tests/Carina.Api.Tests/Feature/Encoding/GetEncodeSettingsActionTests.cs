using System.Net;
using System.Text.Json;

using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.TestSupport;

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

    [Fact(DisplayName = "the encoder the settings resolve to on this machine is stated, also when the choice is left to the machine")]
    public async Task TheEncoderTheSettingsResolveToIsStated()
    {
        await using var onTheCard = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        await using var onTheProcessor = new EncodingFeature();

        (_, JsonElement card) = await onTheCard.GetAsync("/api/encoding/settings");
        (_, JsonElement processor) = await onTheProcessor.GetAsync("/api/encoding/settings");

        Assert.Equal("auto", card.GetProperty("data").GetProperty("encoder").GetString());
        Assert.Equal("vaapi", card.GetProperty("data").GetProperty("resolvedEncoder").GetString());
        Assert.Equal("software", processor.GetProperty("data").GetProperty("resolvedEncoder").GetString());
    }

    [Fact(DisplayName = "a machine that can encode nothing the settings ask for resolves to no encoder, and its quality is not measured")]
    public async Task AMachineThatCanEncodeNothingResolvesToNoEncoder()
    {
        await using var feature = new EncodingFeature(can: MachineCapabilities.Of(CardStanding.NodeMissing, [], "nothing encodes here"));

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal(JsonValueKind.Null, data.GetProperty("resolvedEncoder").ValueKind);
        Assert.Equal("notMeasured", data.GetProperty("quality").GetProperty("state").GetString());
    }

    [Fact(DisplayName = "what the processor encodes is the baseline itself: its quality is not measured and carries no result")]
    public async Task WhatTheProcessorEncodesIsNotMeasured()
    {
        await using var feature = new EncodingFeature();

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement quality = body.GetProperty("data").GetProperty("quality");

        Assert.Equal("notMeasured", quality.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, quality.GetProperty("measuredAt").ValueKind);
        Assert.Empty(quality.GetProperty("deltas").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, quality.GetProperty("sizeRatio").ValueKind);
        Assert.Equal(JsonValueKind.Null, quality.GetProperty("secondsPerMinute").ValueKind);
        Assert.Equal(JsonValueKind.Null, quality.GetProperty("reason").ValueKind);
    }

    [Fact(DisplayName = "settings on a card that were never measured wait to be, and answer the values in use until then")]
    public async Task SettingsNeverMeasuredWaitToBe()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement data = body.GetProperty("data");

        Assert.Equal("waiting", data.GetProperty("quality").GetProperty("state").GetString());
        Assert.Equal(EncodeProfileDefaults.Quantiser, data.GetProperty("quantiser").GetInt32());
        Assert.Equal(EncodeProfileDefaults.RateFactor, data.GetProperty("rateFactor").GetInt32());
    }

    [Fact(DisplayName = "a measured quality answers when it was measured, how each sample stood beside the baseline, the size beside the baseline's and the seconds a minute took")]
    public async Task AMeasuredQualityAnswersWhatWasMeasured()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        EncodeQualityMeasurement measured = feature.Measured(23);

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement quality = body.GetProperty("data").GetProperty("quality");

        Assert.Equal("measured", quality.GetProperty("state").GetString());
        Assert.Equal(measured.MeasuredAt, quality.GetProperty("measuredAt").GetDateTime());
        Assert.Equal(SearchedEncodeQuality.DeltasThatHold, quality.GetProperty("deltas").EnumerateArray().Select(each => each.GetDouble()));
        Assert.Equal(SearchedEncodeQuality.SizeRatio, quality.GetProperty("sizeRatio").GetDouble());
        Assert.Equal(SearchedEncodeQuality.SecondsPerMinute, quality.GetProperty("secondsPerMinute").GetDouble());
        Assert.Equal(JsonValueKind.Null, quality.GetProperty("reason").ValueKind);
    }

    [Fact(DisplayName = "a measurement that failed answers why, one with no recording to cut from says so, and one under way says it is being measured")]
    public async Task AFailedMeasurementAnswersWhy()
    {
        await using var failed = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        await using var sampleless = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        await using var underWay = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        failed.Measurements.Measurements.Add(EncodeQualityMeasurement.Failed(failed.OnTheCard(), EncodingFeature.Noon.AddHours(-1), EncodeQualityReason.ProgrammeFailed));
        sampleless.Measurements.Measurements.Add(EncodeQualityMeasurement.NoSample(sampleless.OnTheCard(), EncodingFeature.Noon.AddHours(-1)));
        underWay.MeasuringNow.Begin(underWay.OnTheCard(), EncodingFeature.Encodes);

        (_, JsonElement why) = await failed.GetAsync("/api/encoding/settings");
        (_, JsonElement none) = await sampleless.GetAsync("/api/encoding/settings");
        (_, JsonElement now) = await underWay.GetAsync("/api/encoding/settings");

        Assert.Equal("failed", why.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
        Assert.Equal("programmeFailed", why.GetProperty("data").GetProperty("quality").GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, none.GetProperty("data").GetProperty("quality").GetProperty("reason").ValueKind);
        Assert.Equal(JsonValueKind.Null, now.GetProperty("data").GetProperty("quality").GetProperty("reason").ValueKind);
        Assert.Equal("noSample", none.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
        Assert.Equal("measuring", now.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
    }

    [Fact(DisplayName = "why a measurement failed is answered only while the settings stand as failed: once it waits to be tried again, or is being measured, the reason is gone and when it was last tried stays")]
    public async Task WhyAMeasurementFailedIsAnsweredOnlyWhileItStandsAsFailed()
    {
        await using var waiting = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        await using var underWay = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        EncodeQualityMeasurement longAgo = EncodeQualityMeasurement.Failed(waiting.OnTheCard(), EncodingFeature.Noon.AddDays(-2), EncodeQualityReason.ProgrammeFailed);
        EncodeQualityMeasurement justNow = EncodeQualityMeasurement.Failed(underWay.OnTheCard(), EncodingFeature.Noon.AddHours(-1), EncodeQualityReason.ProgrammeFailed);
        waiting.Measurements.Measurements.Add(longAgo);
        underWay.Measurements.Measurements.Add(justNow);
        underWay.MeasuringNow.Begin(underWay.OnTheCard(), EncodingFeature.Encodes);

        (_, JsonElement waits) = await waiting.GetAsync("/api/encoding/settings");
        (_, JsonElement runs) = await underWay.GetAsync("/api/encoding/settings");
        JsonElement waited = waits.GetProperty("data").GetProperty("quality");
        JsonElement run = runs.GetProperty("data").GetProperty("quality");

        Assert.Equal("waiting", waited.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, waited.GetProperty("reason").ValueKind);
        Assert.Equal(longAgo.MeasuredAt, waited.GetProperty("measuredAt").GetDateTime());
        Assert.Equal("measuring", run.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("reason").ValueKind);
        Assert.Equal(justNow.MeasuredAt, run.GetProperty("measuredAt").GetDateTime());
    }

    [Fact(DisplayName = "settings that wait because the version of the programme cannot be read, or because this process holds no output root, answer that as the reason they wait")]
    public async Task SettingsThatCannotBeMeasuredForNowAnswerWhy()
    {
        await using var unread = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        await using var rootless = new EncodingFeature(prefer: EncodeEncoder.Vaapi, holdsARoot: false);
        unread.Programme.Named = EncodeQualityCase.VersionUnread;

        (_, JsonElement first) = await unread.GetAsync("/api/encoding/settings");
        (_, JsonElement second) = await rootless.GetAsync("/api/encoding/settings");
        JsonElement cannotRead = first.GetProperty("data").GetProperty("quality");
        JsonElement holdsNone = second.GetProperty("data").GetProperty("quality");

        Assert.Equal(("waiting", "programmeVersionUnread"), (cannotRead.GetProperty("state").GetString(), cannotRead.GetProperty("reason").GetString()));
        Assert.Equal(("waiting", "outputRootNotHeld"), (holdsNone.GetProperty("state").GetString(), holdsNone.GetProperty("reason").GetString()));
    }

    [Fact(DisplayName = "a measured quality that had to settle for the finest value answers that the baseline was not reached, beside its numbers")]
    public async Task AMeasuredQualityBelowTheBaselineSaysSo()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measurements.Measurements.Add(EncodeQualityMeasurement.Measured(feature.OnTheCard(), EncodingFeature.Noon.AddHours(-1), SearchedEncodeQuality.Below()));

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement quality = body.GetProperty("data").GetProperty("quality");

        Assert.Equal(("measured", "belowTheBaseline"), (quality.GetProperty("state").GetString(), quality.GetProperty("reason").GetString()));
        Assert.Equal(2, quality.GetProperty("deltas").GetArrayLength());
    }

    [Fact(DisplayName = "a result measured with another version of the programme is not this machine's result any more")]
    public async Task AResultOfAnotherVersionIsNotThisMachinesResult()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measured(23);
        feature.Programme.Named = "7.0";

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");

        Assert.Equal("waiting", body.GetProperty("data").GetProperty("quality").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").GetProperty("quality").GetProperty("measuredAt").ValueKind);
    }

    [Fact(DisplayName = "settings that keep up answer that nothing is falling behind")]
    public async Task SettingsThatKeepUpAnswerNothingIsFallingBehind()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measured(23);

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");

        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").GetProperty("fallingBehind").ValueKind);
    }

    [Fact(DisplayName = "settings measured, on the cores a run takes now, to take longer than a minute for a minute of picture answer that they are slower than the recording")]
    public async Task SettingsMeasuredSlowerThanTheRecordingSaySo()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measured(23, secondsPerMinute: 61, cores: 2);

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement behind = body.GetProperty("data").GetProperty("fallingBehind");

        Assert.Equal("slowerThanRealTime", behind.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, behind.GetProperty("backlogHours").ValueKind);
    }

    [Fact(DisplayName = "settings measured slow on other cores than a run takes now are not judged slow")]
    public async Task SettingsMeasuredSlowOnOtherCoresAreNotJudgedSlow()
    {
        await using var feature = new EncodingFeature(prefer: EncodeEncoder.Vaapi);
        feature.Measured(23, secondsPerMinute: 61, cores: 6);

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");

        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").GetProperty("fallingBehind").ValueKind);
    }

    [Fact(DisplayName = "a wait longer than a day at the pace of the last week with the settings of now answers how many hours it would take")]
    public async Task AWaitLongerThanADayAnswersHowManyHoursItWouldTake()
    {
        await using var feature = new EncodingFeature();
        EncodeProfile now = feature.Defined();
        feature.Placed(now);
        feature.Pace.Waiting.Add(new EncodeWaitingLength(EncodeJobId.New(), TimeSpan.FromHours(30)));
        feature.Pace.Finished.AddRange(Enumerable.Range(0, 3).Select(_ => new EncodeFinishedPace(EncodeJobId.New(), TimeSpan.FromHours(1), TimeSpan.FromHours(1))));

        (_, JsonElement body) = await feature.GetAsync("/api/encoding/settings");
        JsonElement behind = body.GetProperty("data").GetProperty("fallingBehind");

        Assert.Equal("backlog", behind.GetProperty("reason").GetString());
        Assert.Equal(30, behind.GetProperty("backlogHours").GetDouble(), 6);
        Assert.Equal(EncodingFeature.Noon.AddDays(-7), feature.Pace.AskedSince);
        Assert.Equal(now.Id, feature.Pace.AskedFor);
    }
}

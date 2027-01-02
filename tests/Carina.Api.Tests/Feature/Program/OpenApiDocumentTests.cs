using System.Text.Json.Nodes;

using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Live;
using Carina.Api.Playback;
using Carina.Api.Responder.Playback;
using Carina.Api.Responder.Recordings;
using Carina.Api.Tests.Support;
using Carina.Domain.Streaming;

namespace Carina.Api.Tests.Feature.Program;

[Trait("Category", "Feature")]
public sealed class OpenApiDocumentTests(TestingWebApplicationFactory factory)
    : IClassFixture<TestingWebApplicationFactory>
{
    [Fact]
    public async Task TheDocumentIsStampedWithTheVersionTheApplicationWasBuiltAs()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        Assert.Equal(
            DeclaredVersion.Of(typeof(DeclaredVersion).Assembly),
            document["info"]!["version"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("TunerLedgerRequest")]
    [InlineData("TunerEntryRequest")]
    public async Task TheTunerLedgerSaysItTakesNothingBeyondWhatItNames(string schema)
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        Assert.False(document["components"]!["schemas"]![schema]!["additionalProperties"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EveryDescribedResponseIsJsonOnly()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        string[] declared = ServedOpenApi.Operations(document)
            .SelectMany(operation => operation.Value["responses"]!.AsObject())
            .Select(response => response.Value!["content"]?.AsObject())
            .Where(content => content is not null)
            .SelectMany(content => content!.Select(entry => entry.Key))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["application/json"], declared);
    }

    [Fact]
    public async Task EveryOperationBehindTheDefaultDenyDeclaresItsRefusal()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        string[] withoutRefusal = ServedOpenApi.Operations(document)
            .Where(operation => !AnonymousSurfaces.WhileDeveloping.Admit(operation.Method, operation.Path))
            .Where(operation => operation.Value["responses"]!["401"] is null)
            .Select(operation => $"{operation.Method} {operation.Path}")
            .ToArray();

        Assert.Empty(withoutRefusal);
    }

    [Fact]
    public async Task TheAnonymousEndpointsDoNotClaimTheyCanRefuse()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        JsonObject health = document["paths"]!["/api/health"]!["get"]!["responses"]!.AsObject();
        JsonObject options = document["paths"]![SignInOptions.Path]!["get"]!["responses"]!.AsObject();

        Assert.Null(health["401"]);
        Assert.Null(options["401"]);
    }

    [Fact]
    public async Task EveryOperationCarriesTheNameItsClientWillBeGeneratedFrom()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        string[] named = ServedOpenApi.Operations(document)
            .Select(operation => operation.Value["operationId"]?.GetValue<string>() ?? string.Empty)
            .ToArray();

        Assert.Equal(
            [
                "addCandidateChannel",
                "addSeekEvent",
                "addSkipEvent",
                "applyRuleNow",
                "applyScan",
                "askEncodeMeasurement",
                "askRecordingMoves",
                "cancelEncodeJob",
                "cancelNotificationWatch",
                "cancelReservation",
                "cancelScan",
                "changePassword",
                "collectNow",
                "createNotificationDestination",
                "createNotificationRule",
                "createNotificationWatch",
                "createPushSubscription",
                "createReservation",
                "createRule",
                "deleteCandidateChannel",
                "deleteIntegrityFinding",
                "deleteRecording",
                "deleteReservation",
                "deleteRule",
                "deleteSession",
                "deleteSpeechModel",
                "downloadSpeechModel",
                "exportLogLines",
                "fetchLiveDataBroadcast",
                "forgetArchivedService",
                "forgetRecordingMoves",
                "getCollectionStatus",
                "getDataBroadcastSettings",
                "getDetectedTuners",
                "getDriverCardReader",
                "getDriverStatus",
                "getEncodeDurations",
                "getEncodeSettings",
                "getHealth",
                "getLiveDataBroadcastAit",
                "getLiveDataBroadcastReceiverId",
                "getLivePlaylist",
                "getLogExportSize",
                "getLogSettings",
                "getLogSummary",
                "getMe",
                "getMigrationRecord",
                "getNotificationSettings",
                "getOidcConfig",
                "getProgramme",
                "getProgrammeGuide",
                "getPushKey",
                "getQualitySummary",
                "getQualitySupplyHealth",
                "getQualityTrends",
                "getRecording",
                "getRecordingIntegrity",
                "getRecordingSegments",
                "getReservation",
                "getReservationHealth",
                "getRule",
                "getScan",
                "getSegmentSettings",
                "getSegmentStatus",
                "getService",
                "getServiceLogo",
                "getSessions",
                "getSignInOptions",
                "getStorage",
                "getTunerHealth",
                "getTuners",
                "getVersion",
                "getVideoCaptions",
                "getVideoDataBroadcast",
                "getVideoDataBroadcastModule",
                "getVideoPlaylist",
                "getVideoScrubFrame",
                "getVideoThumbnail",
                "impactOfRules",
                "issueLiveHybridcastTicket",
                "issueLiveTicket",
                "issueVideoTicket",
                "listEncodeJobs",
                "listLiveChannels",
                "listLiveDepartures",
                "listLiveProfiles",
                "listLiveSessions",
                "listLogLines",
                "listNotificationDeliveries",
                "listNotificationDestinations",
                "listNotificationRules",
                "listNotificationWatches",
                "listQualityCandidateScores",
                "listQualityChannels",
                "listQualityIncidents",
                "listQualityRecordings",
                "listQualityThresholds",
                "listQualityTuners",
                "listRecordings",
                "listReservationOutcomes",
                "listReservations",
                "listRules",
                "listScanRuns",
                "listServices",
                "listStorageDisks",
                "logIn",
                "logOut",
                "patchDataBroadcastSettings",
                "patchLogSettings",
                "patchSegmentSettings",
                "patchTuner",
                "planRecordingMoves",
                "playVideo",
                "previewRules",
                "putDataBroadcastSettings",
                "putEncodeSettings",
                "putNotificationSettings",
                "putOidcConfig",
                "putPlaybackPosition",
                "putSelectedChannel",
                "putStorageDestination",
                "putTunerHealthSettings",
                "putTunerLnbPower",
                "putTuners",
                "queueEncodeJob",
                "rebuildEpg",
                "remakeThumbnail",
                "remakeThumbnails",
                "removeNotificationDestination",
                "removeNotificationRule",
                "replacePushSubscription",
                "replaceRule",
                "rerunEncodeJobs",
                "restartDriver",
                "restoreReservation",
                "reviseNotificationDestination",
                "reviseNotificationRule",
                "reviseQualityThreshold",
                "reviseReservation",
                "runRecordingIntegrityCheck",
                "searchProgrammes",
                "startScan",
                "stopRecording",
                "stopRecordingMoves",
                "stopSpeechModelDownload",
                "switchRule",
                "switchStorageDisk",
                "testNotificationDestination",
                "transmitLiveDataBroadcast",
                "useStorageDisk",
            ],
            named.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(named.Length, named.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task NoNameInTheDocumentIsAnInternalClassName()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        string[] tags = ServedOpenApi.Operations(document)
            .SelectMany(operation => operation.Value["tags"]!.AsArray())
            .Select(tag => tag!.GetValue<string>())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        string[] declared = document["tags"]!
            .AsArray()
            .Select(tag => tag!["name"]!.GetValue<string>())
            .ToArray();

        Assert.Equal(
            [
                "live",
                "videos",
                "services",
                "version",
                "tuners",
                "storage",
                "segments",
                "rules",
                "reservations",
                "recordings",
                "quality",
                "notifications",
                "migration",
                "logs",
                "health",
                "epg",
                "programs",
                "encoding",
                "driver",
                "data-broadcast",
                "auth",
            ],
            tags);
        Assert.Equal(tags, declared);
        Assert.DoesNotContain(tags, tag => tag.EndsWith("Action", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "FR-017: a browser's live playlist is described by the profile and the sound it is asked in, and the surfaces a key opens are named in the description rather than described")]
    public async Task ABrowsersLivePlaylistIsDescribedAndTheSurfacesAKeyOpensAreNamed()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/live/{networkId}-{serviceId}/hls.m3u8"]!["get"]!;
        string described = document["info"]!["description"]!.GetValue<string>();

        Assert.Equal(LiveHlsDelivery.ThePlaylistIsCalled, operation["operationId"]!.GetValue<string>());
        Assert.Equal(
            ["profile", "sound"],
            operation["parameters"]!.AsArray()
                .Where(parameter => parameter!["in"]!.GetValue<string>() == "query")
                .Select(parameter => parameter!["name"]!.GetValue<string>())
                .Order(StringComparer.Ordinal)
                .ToArray());
        Assert.Contains("/api/hls/{key}/index.m3u8", described, StringComparison.Ordinal);
        Assert.Contains("`.m3u8`", described, StringComparison.Ordinal);
        Assert.Null(document["paths"]!["/api/hls/{key}/index.m3u8"]);
    }

    [Fact(DisplayName = "FR-017: a recording's playlist is described by the second it starts at, the profile and the sound it is asked in")]
    public async Task ARecordingsPlaylistIsDescribed()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/videos/{id}/hls.m3u8"]!["get"]!;

        Assert.Equal(RecordingHlsDelivery.ThePlaylistIsCalled, operation["operationId"]!.GetValue<string>());
        Assert.Equal(
            ["from", "profile", "sound"],
            operation["parameters"]!.AsArray()
                .Where(parameter => parameter!["in"]!.GetValue<string>() == "query")
                .Select(parameter => parameter!["name"]!.GetValue<string>())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Fact]
    public async Task TheDocumentPointsAtTheSameOriginRatherThanAHost()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        string[] servers = document["servers"]!
            .AsArray()
            .Select(server => server!["url"]!.GetValue<string>())
            .ToArray();

        Assert.Equal(["/"], servers);
    }

    [Fact]
    public async Task EveryEnumSaysWhatItsValuesAre()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        string[] untyped = document["components"]!["schemas"]!
            .AsObject()
            .Where(schema => schema.Value!["enum"] is not null)
            .Where(schema => !SaysItIsAString(schema.Value!["type"]))
            .Select(schema => schema.Key)
            .ToArray();

        Assert.Empty(untyped);
    }

    [Fact]
    public async Task TheDocumentIsWrittenInTheOpenApiVersionTheClientGeneratorReads()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        Assert.StartsWith("3.1.", document["openapi"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/reservations", "origin", "ReservationOrigin")]
    [InlineData("/api/reservations", "sort", "ReservationSort")]
    [InlineData("/api/recordings", "standing", "RecordingStanding")]
    [InlineData("/api/recordings", "drops", "DropReading")]
    [InlineData("/api/recordings", "sort", "RecordingSort")]
    [InlineData("/api/quality/trends", "subject", "QualityTrendSubject")]
    [InlineData("/api/quality/channels", "sort", "QualityGroupSort")]
    [InlineData("/api/quality/recordings", "sort", "QualityRecordingSort")]
    [InlineData("/api/quality/tuners", "sort", "QualityGroupSort")]
    [InlineData("/api/live/channels", "sort", "LiveChannelSort")]
    [InlineData("/api/programs", "type", "TuneSystem")]
    [InlineData("/api/logs", "source", "LogSource")]
    [InlineData("/api/logs/export", "source", "LogSource")]
    [InlineData("/api/logs/export/size", "source", "LogSource")]
    public async Task AnEnumTakenFromTheQueryIsTheSchemaABodySpellsItWith(string path, string name, string schema)
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode parameter = document["paths"]![path]!["get"]!["parameters"]!
            .AsArray()
            .Single(parameter => parameter!["name"]!.GetValue<string>() == name)!;
        string[] values = [.. document["components"]!["schemas"]![schema]!["enum"]!
            .AsArray()
            .Where(value => value is not null)
            .Select(value => value!.GetValue<string>())];

        Assert.Equal($"#/components/schemas/{schema}", parameter["schema"]!["$ref"]?.GetValue<string>());
        Assert.All(values, value => Assert.True(char.IsLower(value[0]), value));
    }

    [Theory]
    [InlineData("DropReading")]
    [InlineData("QualityGroupSort")]
    [InlineData("QualityRecordingSort")]
    public async Task AnEnumOnlyTheQueryTakesAndMayLeaveOutSaysItCanBeAbsent(string schema)
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode described = document["components"]!["schemas"]![schema]!;

        Assert.Equal(
            ["null", "string"],
            described["type"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Contains(null, described["enum"]!.AsArray());
    }

    [Fact]
    public async Task AnEnumAValueCanBeAbsentFromSaysSoBesideTheValuesItHas()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode outcome = document["components"]!["schemas"]!["RecordingOutcome"]!;
        string[] values = [.. outcome["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent")];

        Assert.Equal(
            ["null", "string"],
            outcome["type"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(["complete", "truncated", "failed", "absent"], values);
    }

    [Fact]
    public async Task AStateChangingPostWithNoBodyDescribesNoBodyThoughOneStillHasToNameJson()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode run = document["paths"]!["/api/recordings/integrity/run"]!["post"]!;
        JsonNode picture = document["paths"]!["/api/recordings/{id}/thumbnail"]!["post"]!;

        Assert.Null(run["requestBody"]);
        Assert.Null(picture["requestBody"]);
    }

    [Fact]
    public async Task AShortfallAValueCanBeAbsentFromSaysSoBesideTheValuesItHas()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode shortfall = document["components"]!["schemas"]!["DiskShortfall"]!;

        Assert.Equal(
            ["null", "string"],
            shortfall["type"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(
            [
                "rootsUnknown",
                "rootUndeclared",
                "rootUnmeasured",
                "rootNotWritable",
                "noRoomLeft",
                "shortOfTheEstimate",
                "absent",
            ],
            shortfall["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent").ToArray());
    }

    [Fact(DisplayName = "a live profile names the formats this machine transcodes it in, each spelled the way the wire and the playing ask for it")]
    public async Task ALiveProfileNamesTheFormatsThisMachineTranscodesItIn()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode profile = document["components"]!["schemas"]!["LiveProfileResponder"]!;
        JsonNode codec = document["components"]!["schemas"]!["VideoCodec"]!;

        Assert.Equal("array", profile["properties"]!["formats"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "#/components/schemas/VideoCodec",
            profile["properties"]!["formats"]!["items"]!["$ref"]!.GetValue<string>());
        Assert.Contains("formats", profile["required"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Equal(
            VideoCodecs.Names,
            codec["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task TheClassesASweepCanNameAreSpelledInTheDocumentTheWayTheEndpointSpellsThem()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode fault = document["components"]!["schemas"]!["IntegrityFault"]!;

        Assert.Equal("string", fault["type"]!.GetValue<string>());
        Assert.Equal(
            ["sizeDisagrees", "noLedgerRow", "fileMissing", "fileEmpty", "emptyThoughComplete", "thumbnailMissing"],
            fault["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task TheWaysARecordingRequestCanBeRefusedAreSpelledInTheDocument()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode refusal = document["components"]!["schemas"]!["RecordingFailure"]!;

        Assert.Equal(
            [
                "noSuchRecording",
                "alreadyEnded",
                "notBeingWritten",
                "stillRecording",
                "driverUnreachable",
                "driverRefused",
                "nowhereToPutPictures",
                "fileOutOfReach",
                "rootOutOfReach",
                "filesLeftBehind",
                "oneIsAlreadyBeingDiscarded",
                "tookTooLong",
                "beingEncoded",
                "beingMoved",
            ],
            refusal["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task TheWaysASweepCanBeRefusedAreSpelledInTheDocument()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode refusal = document["components"]!["schemas"]!["SweepRefusal"]!;

        Assert.Equal("string", refusal["type"]!.GetValue<string>());
        Assert.Equal(
            ["none", "oneIsAlreadyRunning", "tooSoonAfterTheLastOne"],
            refusal["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task WhatARootAnswersIsDescribedFieldByFieldAndNoneOfThemIsAPath()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode root = document["components"]!["schemas"]!["StorageRootResponder"]!;

        Assert.Equal(
            ["name", "freeBytes", "totalBytes", "writable", "committedBytes", "recordingsInFlight", "shortfall"],
            root["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact]
    public async Task WhatARecordingAnswersIsDescribedFieldByFieldWithWhenItWasWeighedAndTheEndItWasPromised()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode properties = document["components"]!["schemas"]!["RecordingResponder"]!["properties"]!;

        Assert.Equal(
            [
                "id", "reservationId", "programme", "standing", "outcome", "outcomeDetail", "startedAt", "stoppedAt",
                "abortedAt", "expectedWindow", "promisedWindowEnd", "writtenDurationMs", "resumeCount", "fileSizeBytes",
                "observedAt", "outputRoot", "fileName", "tunerDeviceId", "drops", "thumbnail", "broadcastGroup", "encode",
                "unfinishedDeletion", "leftScrambled", "descrambledAt", "gaps", "missedMs", "watchedPositionSec",
                "move",
            ],
            properties.AsObject().Select(entry => entry.Key).ToArray());
        string[] watchedTypes = [.. properties["watchedPositionSec"]!["type"]!.AsArray().Select(type => type!.GetValue<string>())];

        Assert.Contains("number", watchedTypes, StringComparer.Ordinal);
        Assert.Contains("null", watchedTypes, StringComparer.Ordinal);
        Assert.Equal(
            RecordingResponder.HowFarTheViewerWatched,
            properties["watchedPositionSec"]!["description"]!.GetValue<string>());
        Assert.Contains(
            "watchedPositionSec",
            document["components"]!["schemas"]!["RecordingResponder"]!["required"]!.AsArray().Select(name => name!.GetValue<string>()),
            StringComparer.Ordinal);

        foreach (string time in new[] { "promisedWindowEnd", "observedAt" })
        {
            Assert.True(SaysItIsAString(properties[time]!["type"]), time);
            Assert.Equal("date-time", properties[time]!["format"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task WhatARecordingCountedIsDescribedWithItsScramblingJudgedApartInTheSameVocabulary()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode properties = document["components"]!["schemas"]!["RecordingDropsResponder"]!["properties"]!;

        Assert.Equal(
            [
                "quality", "scrambleQuality", "ccMeasured", "ccDroppedPackets", "ccTotalPackets", "scrambledPackets",
                "eovfCount", "measuredUpdatedAt",
            ],
            properties.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(properties["quality"]!.ToJsonString(), properties["scrambleQuality"]!.ToJsonString());
    }

    [Fact(DisplayName = "what became of a reservation is described with who was displaced in the shape of who is recorded instead")]
    public async Task WhatBecameOfAReservationIsDescribedWithWhoWasDisplaced()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode properties = document["components"]!["schemas"]!["ReservationSettlementResponder"]!["properties"]!;

        Assert.Equal(
            ["reservation", "verdict", "instead", "seatsLeftOut", "displaced"],
            properties.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(properties["instead"]!.ToJsonString(), properties["displaced"]!.ToJsonString());
    }

    [Fact(DisplayName = "FR-2: a reservation describes why it ended without a recording, in the vocabularies the ledger already speaks")]
    public async Task Fr2AReservationDescribesWhyItEndedWithoutARecording()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonNode reservation = schemas["ReservationResponder"]!;
        JsonNode ended = schemas["ReservationEndedWithoutResponder"]!;
        JsonNode instead = schemas["ReservationRecordedInsteadResponder"]!;
        string[] kinds = [.. schemas["ReservationEndingKind"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>())];

        Assert.Contains("endedWithout", reservation["required"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.Contains(
            "/ReservationEndedWithoutResponder",
            reservation["properties"]!["endedWithout"]!.ToJsonString(),
            StringComparison.Ordinal);
        Assert.Equal(
            ["kind", "tuneFailure", "gaveUpBecause", "recordedInstead", "at"],
            ended["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(["competing", "missed", "tuneFailure", "recordingFailure"], kinds);
        Assert.Contains("/TuneFailureKind", ended["properties"]!["tuneFailure"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("/RetryGiveUp", ended["properties"]!["gaveUpBecause"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("date-time", ended["properties"]!["at"]!["format"]!.GetValue<string>());
        Assert.Equal(["id", "title"], instead["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "FR-5: a take of the preview says whether it was left out as a shadow")]
    public async Task Fr5ATakeOfThePreviewSaysWhetherItWasLeftOutAsAShadow()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode take = document["components"]!["schemas"]!["RulePreviewTakeResponder"]!;

        Assert.Equal("boolean", take["properties"]!["excludedAsShadow"]!["type"]!.GetValue<string>());
        Assert.Contains("excludedAsShadow", take["required"]!.AsArray().Select(name => name!.GetValue<string>()));
    }

    [Fact(DisplayName = "a recording on the quality list is described with its gaps judged in the vocabulary its measures are")]
    public async Task ARecordingOnTheQualityListIsDescribedWithItsGapsJudged()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonNode gap = schemas["QualityGapVerdictResponder"]!["properties"]!;

        Assert.Equal(
            [
                "id", "networkId", "serviceId", "kind", "tunerDeviceId", "startedAt", "measuredUpdatedAt", "standing",
                "droppedPackets", "totalPackets", "scrambledPackets", "overflows", "verdicts", "gap",
            ],
            schemas["QualityRecordingResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(["standing", "count", "missedMs"], gap.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            schemas["QualityVerdictResponder"]!["properties"]!["standing"]!.ToJsonString(),
            gap["standing"]!.ToJsonString());
    }

    [Fact]
    public async Task WhatARecordingSaysAboutEncodingCarriesWhetherItAsksForOneBesideWhereItStands()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode encode = document["components"]!["schemas"]!["RecordingEncodeResponder"]!;
        JsonNode properties = encode["properties"]!;

        Assert.Equal(
            ["standing", "whenRecorded"],
            properties.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal("boolean", properties["whenRecorded"]!["type"]!.GetValue<string>());
        Assert.Equal(
            ["standing", "whenRecorded"],
            encode["required"]!.AsArray().Select(name => name!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData("RecordingResponder")]
    [InlineData("ReservationOutcomeResponder")]
    public async Task WhatWasLeftScrambledIsAlwaysAnsweredBesideWhenItWasDescrambled(string schema)
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode described = document["components"]!["schemas"]!.AsObject()[schema]!;
        JsonNode properties = described["properties"]!;
        string[] required = [.. described["required"]!.AsArray().Select(name => name!.GetValue<string>())];

        Assert.Equal("boolean", properties["leftScrambled"]!["type"]!.GetValue<string>());
        Assert.True(SaysItIsAString(properties["descrambledAt"]!["type"]));
        Assert.Equal("date-time", properties["descrambledAt"]!["format"]!.GetValue<string>());
        Assert.Contains("null", properties["descrambledAt"]!["type"]!.AsArray().Select(type => type!.GetValue<string>()));
        Assert.Contains("leftScrambled", required);
        Assert.Contains("descrambledAt", required);
    }

    private static bool SaysItIsAString(JsonNode? declared)
        => declared switch
        {
            JsonArray named => named.Any(value => value?.GetValue<string>() == "string"),
            JsonValue named => named.GetValue<string>() == "string",
            _ => false,
        };

    [Fact]
    public async Task ThePlanOfARecordingDescribesTheChaptersItCarriesAsAShapeOfItsOwn()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonObject schemas = document["components"]!["schemas"]!.AsObject();
        JsonNode chapters = schemas["PlaybackPlanResponder"]!["properties"]!["chapters"]!;

        Assert.Equal("array", chapters["type"]!.GetValue<string>());
        Assert.EndsWith(
            "/PlaybackChapterResponder",
            chapters["items"]!["$ref"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Equal(
            ["startsAtSec", "endsAtSec", "kind", "skippable"],
            schemas["PlaybackChapterResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "BR-CD-001: the plan keeps every name it had and adds how far the recording's time stands ahead of the file's, seconds or nothing as the plan's other seconds are, described in the document")]
    public async Task ThePlanAddsHowFarTheRecordingsTimeStandsAhead()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode plan = document["components"]!["schemas"]!["PlaybackPlanResponder"]!;
        JsonNode offset = plan["properties"]!["recordingOffsetSec"]!;

        Assert.Equal(
            [
                "standing", "route", "source", "alternative", "externalPlayerSources", "seeking", "canSeek", "transcodes",
                "showsAsAWholeRecording", "mediaType", "bytes", "resumeAtSec", "sounds", "chapters", "captions", "artefactFile",
                "recordingOffsetSec",
            ],
            plan["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        string[] types = [.. offset["type"]!.AsArray().Select(type => type!.GetValue<string>())];

        Assert.Contains("number", types, StringComparer.Ordinal);
        Assert.Contains("null", types, StringComparer.Ordinal);
        Assert.True(JsonNode.DeepEquals(plan["properties"]!["resumeAtSec"]!["type"], offset["type"]));
        Assert.Contains("recordingOffsetSec", plan["required"]!.AsArray().Select(name => name!.GetValue<string>()), StringComparer.Ordinal);
        Assert.Equal(PlaybackPlanResponder.HowFarTheRecordingsTimeStandsAhead, offset["description"]!.GetValue<string>());
    }

    [Fact(DisplayName = "the plan says which of the two files it plays and which other one it could be asked for")]
    public async Task ThePlanNamesWhatItPlaysAndTheOtherOneItCouldBeAskedFor()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode plan = document["components"]!["schemas"]!["PlaybackPlanResponder"]!;
        string[] properties = [.. plan["properties"]!.AsObject().Select(entry => entry.Key)];
        string[] required = [.. plan["required"]!.AsArray().Select(name => name!.GetValue<string>())];

        Assert.Contains("source", properties, StringComparer.Ordinal);
        Assert.Contains("alternative", properties, StringComparer.Ordinal);
        Assert.Contains("source", required, StringComparer.Ordinal);
        Assert.Contains("alternative", required, StringComparer.Ordinal);
        Assert.EndsWith(
            "/PlaybackSource",
            plan["properties"]!["source"]!["$ref"]!.GetValue<string>(),
            StringComparison.Ordinal);

        string[] otherOne =
        [
            .. plan["properties"]!["alternative"]!["oneOf"]!
                .AsArray()
                .Select(said => said!["type"]?.GetValue<string>() ?? said!["$ref"]!.GetValue<string>()),
        ];

        Assert.Contains("null", otherOne, StringComparer.Ordinal);
        Assert.Contains(otherOne, said => said.EndsWith("/PlaybackSource", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the two things a recording can be played from are spelled in the document the way the plan spells them")]
    public async Task TheTwoThingsARecordingCanBePlayedFromAreSpelledInTheDocumentTheWayThePlanSpellsThem()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode source = document["components"]!["schemas"]!["PlaybackSource"]!;

        Assert.Equal(
            ["artefact", "recording"],
            source["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task BrPd017ThePlanSaysWhetherCaptionsCanBeDrawnInTheThreeWordsTheDocumentSpells()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode plan = document["components"]!["schemas"]!["PlaybackPlanResponder"]!;

        Assert.EndsWith(
            "/CaptionStanding",
            plan["properties"]!["captions"]!["$ref"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Contains("captions", plan["required"]!.AsArray().Select(name => name!.GetValue<string>()), StringComparer.Ordinal);
        Assert.Equal(
            ["ready", "coming", "none"],
            document["components"]!["schemas"]!["CaptionStanding"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task BrPd017TheCaptionsOfARecordingAreDescribedWithWhatACallerSendsAndWhatComesBack()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/videos/{id}/captions"]!["get"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["decodes", "from", "id", "source"],
            operation["parameters"]!.AsArray().Select(parameter => parameter!["name"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["200", "400", "401", "404", "409", "500"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["canvas", "untilSec", "cues"],
            schemas["CaptionWindowResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["atSec", "picture"],
            schemas["CaptionCueResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["left", "top", "width", "height", "png"],
            schemas["CaptionPictureResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal("byte", schemas["CaptionPictureResponder"]!["properties"]!["png"]!["format"]!.GetValue<string>());
    }

    [Fact(DisplayName = "BR-BV-004: the catalog of a recording's data broadcast is described with what a caller sends and what comes back")]
    public async Task TheCatalogOfADataBroadcastIsDescribedWithWhatACallerSendsAndWhatComesBack()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/videos/{id}/data-broadcast"]!["get"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["decodes", "from", "id", "source"],
            operation["parameters"]!.AsArray().Select(parameter => parameter!["name"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["200", "400", "401", "404", "409", "500"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["entryTag", "autoStart", "startup", "incomplete", "carousels", "events"],
            schemas["DataBroadcastTimelineResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["tag", "downloadId", "versions"],
            schemas["DataBroadcastCarouselResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["id", "version", "fromSec", "toSec", "size"],
            schemas["DataBroadcastVersionResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["group", "id", "type", "immediate", "atSec", "privateData", "componentTag"],
            schemas["DataBroadcastEventResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal("byte", schemas["DataBroadcastEventResponder"]!["properties"]!["privateData"]!["format"]!.GetValue<string>());
    }

    [Fact(DisplayName = "BR-CV-002: the segment settings are described with the skip threshold, when it last changed and the speech model, and a change names the threshold and the speech model, either of which may be left out")]
    public async Task TheSegmentSettingsAreDescribedWithTheSkipThreshold()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["skipThreshold", "skipThresholdChangedAt", "speechModel"],
            schemas["SegmentSettingsResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["skipThreshold", "speechModel"],
            schemas["PatchSegmentSettingsRequest"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Null(schemas["PatchSegmentSettingsRequest"]!["required"]);
    }

    [Fact(DisplayName = "BR-BD-016: the data broadcast settings are described with the postal code, the prefecture, the five switches, when anything changed and when they were last switched, and a change names both, neither of which may be left out")]
    public async Task TheDataBroadcastSettingsAreDescribedWithWhereTheReceiverIs()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonNode request = schemas["PutDataBroadcastSettingsRequest"]!;
        JsonNode responder = schemas["DataBroadcastSettingsResponder"]!;

        Assert.Equal(
            ["postalCode", "prefecture", "opensAutomatically", "allowsCommunication", "handsTheReceiverId", "allowsHybridcast", "playsSounds", "changedAt", "switchesChangedAt"],
            responder["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["allowsCommunication", "allowsHybridcast", "handsTheReceiverId", "opensAutomatically", "playsSounds"],
            responder["required"]!.AsArray().Select(name => name!.GetValue<string>()).Where(name => name is not ("postalCode" or "prefecture" or "changedAt" or "switchesChangedAt")).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["postalCode", "prefecture"],
            request["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["postalCode", "prefecture"],
            request["required"]!.AsArray().Select(name => name!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "BR-BD-016: switching the data broadcast settings names any of the five switches, none of which is required")]
    public async Task SwitchingTheDataBroadcastSettingsNamesAnyOfTheFive()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode request = document["components"]!["schemas"]!["PatchDataBroadcastSettingsRequest"]!;

        Assert.Equal(
            ["opensAutomatically", "allowsCommunication", "handsTheReceiverId", "allowsHybridcast", "playsSounds"],
            request["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Null(request["required"]);
        Assert.NotNull(document["paths"]!["/api/data-broadcast/settings"]!["patch"]);
    }

    [Fact(DisplayName = "FR-002: the deliveries are asked for by a destination that may be left out, the page size and the next a page answered with, and a page answers its size, its deliveries each naming its destination and where the next one starts")]
    public async Task TheDeliveriesOfADestinationAreDescribedWithWhereTheNextPageStarts()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonArray parameters = document["paths"]!["/api/notifications/deliveries"]!["get"]!["parameters"]!.AsArray();
        JsonNode after = parameters.Single(parameter => parameter!["name"]!.GetValue<string>() == "after")!;
        JsonNode next = schemas["NotificationDeliveryListResponder"]!["properties"]!["next"]!;

        Assert.Equal(
            ["destinationId", "perPage", "after"],
            parameters.Select(parameter => parameter!["name"]!.GetValue<string>()).ToArray());
        Assert.Equal("query", after["in"]!.GetValue<string>());
        Assert.All(parameters, parameter => Assert.NotEqual(true, parameter!["required"]?.GetValue<bool>()));
        Assert.Contains("destinationId", Properties(schemas, "NotificationDeliveryResponder"));
        Assert.True(SaysItIsAString(after["schema"]!["type"]));
        Assert.Equal(["perPage", "items", "next"], Properties(schemas, "NotificationDeliveryListResponder"));
        Assert.Equal(
            ["null", "string"],
            next["type"]!.AsArray().Select(value => value!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "the encode settings are described as one set, with what can be chosen on this machine and whether encoding falls behind, and are saved with the same five choices")]
    public async Task TheEncodeSettingsAreDescribedAsOneSet()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            [
                "automatically",
                "mostCores",
                "coresThisMachineHas",
                "subject",
                "stored",
                "updatedAt",
                "whereArtefactsGo",
                "codec",
                "encoder",
                "resolution",
                "deinterlace",
                "outputRoot",
                "rateFactor",
                "quantiser",
                "choices",
                "resolvedEncoder",
                "quality",
                "fallingBehind",
            ],
            schemas["EncodeAutoRunResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["reason", "backlogHours"],
            schemas["EncodeFallingBehindResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["slowerThanRealTime", "backlog"],
            schemas["EncodeFallingBehindReason"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(
            ["state", "measuredAt", "deltas", "sizeRatio", "secondsPerMinute", "reason"],
            schemas["EncodeQualityResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["measured", "notMeasured", "measuring", "waiting", "failed", "noSample"],
            schemas["EncodeQualityState"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(
            ["codecs", "encoders", "outputRoots"],
            schemas["EncodeChoicesResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["automatically", "mostCores", "codec", "encoder", "resolution", "deinterlace", "outputRoot"],
            schemas["PutEncodeSettingsRequest"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["auto", "software", "vaapi", "nvenc"],
            schemas["EncodeEncoderChoice"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact(DisplayName = "asking for the quality to be measured again takes no body and answers the settings as accepted, or a conflict when there is nothing to measure")]
    public async Task AskingForAMeasurementIsDescribed()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode asked = document["paths"]!["/api/encoding/measurement"]!["post"]!;

        Assert.Equal("askEncodeMeasurement", asked["operationId"]!.GetValue<string>());
        Assert.Null(asked["requestBody"]);
        Assert.True(asked["responses"]!.AsObject().ContainsKey("202"));
        Assert.True(asked["responses"]!.AsObject().ContainsKey("409"));
        Assert.False(asked["responses"]!.AsObject().ContainsKey("200"));
    }

    [Fact(DisplayName = "a job says the codec and the encoder it used, and no profile or destination is described any more")]
    public async Task AJobSaysTheCodecAndTheEncoderItUsed()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        string[] job = [.. schemas["EncodeJobResponder"]!["properties"]!.AsObject().Select(entry => entry.Key)];

        Assert.Contains("codec", job);
        Assert.Contains("encoder", job);
        Assert.DoesNotContain(schemas.AsObject(), entry => entry.Key.Contains("EncodeProfile", StringComparison.Ordinal));
        Assert.DoesNotContain(schemas.AsObject(), entry => entry.Key.Contains("EncodeDestination", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a job says why it made its artefact again and what it kept, in the values that take")]
    public async Task AJobSaysWhyItMadeItsArtefactAgain()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.True(schemas["EncodeJobResponder"]!["properties"]!.AsObject().ContainsKey("remade"));
        Assert.Equal(
            ["largerThanTheSource", "stillLargerThanTheSource", "noSmallerTheSecondTime", "absent"],
            schemas["EncodeRemake"]!["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent").ToArray());
    }

    [Fact(DisplayName = "BR-CD-029: the status of CM, OP and ED detection is described with the recordings a skip is offered in beside those there are")]
    public async Task TheSegmentStatusDescribesTheRecordingsASkipIsOfferedIn()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["skippable", "learning", "skipThreshold", "speech"], Properties(schemas, "SegmentStatusResponder"));
        Assert.Equal(["recordings", "cm", "opening", "ending"], Properties(schemas, "SkippableResponder"));
        Assert.Equal(["recordings", "byLearning"], Properties(schemas, "SkippableThemeResponder"));
        Assert.Equal(["current"], Properties(schemas, "SkipThresholdResponder"));
    }

    [Fact(DisplayName = "BR-CD-032: the status of CM, OP and ED detection describes the speech models, how each stands and why one could not be downloaded")]
    public async Task TheSegmentStatusDescribesTheSpeechModels()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["chosen", "models", "recordings", "heard"], Properties(schemas, "SpeechResponder"));
        Assert.Equal(["id", "bytes", "state", "received", "failure", "short"], Properties(schemas, "SpeechModelResponder"));
        Assert.Equal(["missing", "waiting", "downloading", "failed", "checking", "ready", "inUse"], Named(schemas, "SpeechModelState"));
        Assert.Equal(["noSpace", "unreachable", "notWritable", "damaged"], Named(schemas, "SpeechModelFailure").Where(name => name is not "absent"));
        Assert.Equal(["refusal"], Properties(schemas, "SpeechModelRefusedResponder"));
        Assert.Equal(["noSuchModel", "notReady", "chosen", "inUse", "downloading", "waiting", "notDeleted"], Named(schemas, "SpeechModelRefusal"));

        static string[] Named(JsonNode schemas, string name) => [.. schemas[name]!["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent")];
    }

    [Fact(DisplayName = "BR-CD-029: the status of CM, OP and ED detection describes, for the opening and the ending, whether what was learned is in use and how far it has come")]
    public async Task TheSegmentStatusDescribesWhatWasLearned()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonNode learning = schemas["ThemeLearningResponder"]!["properties"]!;
        JsonNode theme = schemas["LearnedThemeResponder"]!["properties"]!;

        Assert.Equal(["opening", "ending"], Properties(schemas, "ThemeLearningResponder"));
        Assert.EndsWith("/LearnedThemeResponder", learning["opening"]!["$ref"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.EndsWith("/LearnedThemeResponder", learning["ending"]!["$ref"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(["use", "progress"], Properties(schemas, "LearnedThemeResponder"));
        Assert.EndsWith("/LearnedUse", theme["use"]!["$ref"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(["preparing", "inUse", "paused"], schemas["LearnedUse"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact(DisplayName = "BR-CS-003, BR-CD-039: the settings, the status and the speech models are described under the segments with the answers they give, and neither a version to choose nor what a version was judged by is described any more")]
    public async Task TheSettingsTheStatusAndTheSpeechModelsAreDescribedUnderTheSegments()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        string[] schemas = [.. document["components"]!["schemas"]!.AsObject().Select(entry => entry.Key)];

        Assert.Equal(
            [
                "DELETE /api/segments/speech-models/{id} deleteSpeechModel 200 401 404 409 500",
                "DELETE /api/segments/speech-models/{id}/download stopSpeechModelDownload 200 401 404 500",
                "GET /api/segments/settings getSegmentSettings 200 401 500",
                "GET /api/segments/status getSegmentStatus 200 401 500",
                "PATCH /api/segments/settings patchSegmentSettings 200 400 401 409 500",
                "POST /api/segments/speech-models/{id}/download downloadSpeechModel 202 401 404 500",
            ],
            Described(document, "/api/segments"));
        Assert.DoesNotContain(
            schemas,
            name => name.Contains("SegmentVersion", StringComparison.Ordinal)
                    || name.Contains("SegmentEvidence", StringComparison.Ordinal)
                    || name.Contains("SegmentMetrics", StringComparison.Ordinal)
                    || name.Contains("AdoptionVerdict", StringComparison.Ordinal));
    }

    private static string[] Properties(JsonNode schemas, string name)
        => [.. schemas[name]!["properties"]!.AsObject().Select(entry => entry.Key)];

    [Fact(DisplayName = "BR-CV-001: the stretches of a recording are read on a path of their own that takes nothing, described by where they come from, how they stand and the stretches in the recording's own time")]
    public async Task TheStretchesOfARecordingAreDescribed()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonObject path = document["paths"]!["/api/recordings/{id}/segments"]!.AsObject();
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["get"], path.Select(entry => entry.Key).Where(key => key is not "parameters").Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["lengthSec", "source", "state", "modelVersion", "detectedAt", "cmShare", "segments"],
            schemas["RecordingSegmentsResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["startsAtSec", "endsAtSec", "kind", "probability"],
            schemas["RecordingSegmentResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.EndsWith("/SegmentKind", schemas["RecordingSegmentResponder"]!["properties"]!["kind"]!["$ref"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(["programme", "break", "opening", "ending"], schemas["SegmentKind"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(["none", "detected"], schemas["SegmentSource"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(
            ["none", "marked", "nothingFound", "discarded"],
            schemas["SegmentStandingState"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact(DisplayName = "BR-CA-001, BR-CV-001: a skip event is taken under the recording, described by what it is sent and answers, and nothing there takes an answer from a person")]
    public async Task TheSkipEventsAreDescribedAndNoAnswerIsTaken()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonObject paths = document["paths"]!.AsObject();
        JsonObject schemas = document["components"]!["schemas"]!.AsObject();

        Assert.Equal(["post"], paths["/api/recordings/{id}/skips"]!.AsObject().Select(entry => entry.Key).Where(key => key is not "parameters").ToArray());
        Assert.DoesNotContain(paths, entry => entry.Key.Contains("answer", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(schemas, entry => entry.Key.Contains("Answer", StringComparison.Ordinal) || entry.Key.Contains("PutRecordingSegments", StringComparison.Ordinal));
        Assert.Equal(
            ["event", "kind", "fromSec", "toSec", "modelVersion"],
            schemas["AddSkipEventRequest"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["happenedAt", "event", "kind", "fromSec", "toSec", "modelVersion"],
            schemas["SkipEventResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["skipped", "dismissed", "returned"],
            schemas["ViewerActionKind"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact(DisplayName = "BR-CV-003: the action and kind of a skip event are read as text but listed with the values they take, either of which may be left out")]
    public async Task TheTextASkipEventReadListsItsValues()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["skipped", "dismissed", "returned", "absent"], Choices(schemas["AddSkipEventRequest"]!["properties"]!["event"]!));
        Assert.Equal(["break", "opening", "ending", "absent"], Choices(schemas["AddSkipEventRequest"]!["properties"]!["kind"]!));
        Assert.All(
            [schemas["AddSkipEventRequest"]!["properties"]!["event"]!, schemas["AddSkipEventRequest"]!["properties"]!["kind"]!],
            property => Assert.Equal(["null", "string"], property["type"]!.AsArray().Select(value => value!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray()));

        static string[] Choices(JsonNode property)
            => [.. property["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent")];
    }

    [Fact(DisplayName = "BR-CV-004: a seek is taken under the recording beside the skip events, described by what it is sent and answers, whether it went forward or came back and how it was made read as text but listed with the values they take")]
    public async Task TheSeeksAreDescribedBesideTheSkipEvents()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonObject paths = document["paths"]!.AsObject();
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["post"], paths["/api/recordings/{id}/seeks"]!.AsObject().Select(entry => entry.Key).Where(key => key is not "parameters").ToArray());
        Assert.Equal(
            ["event", "means", "fromSec", "toSec"],
            schemas["AddSeekEventRequest"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["happenedAt", "event", "means", "fromSec", "toSec"],
            schemas["SeekEventResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(["forward", "returned", "absent"], Choices(schemas["AddSeekEventRequest"]!["properties"]!["event"]!));
        Assert.Equal(["bar", "step", "chapter", "key", "absent"], Choices(schemas["AddSeekEventRequest"]!["properties"]!["means"]!));
        Assert.Equal(["forward", "returned"], schemas["SeekAction"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(["bar", "step", "chapter", "key"], schemas["SeekMeans"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());

        static string[] Choices(JsonNode property)
            => [.. property["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent")];
    }

    [Fact(DisplayName = "BR-BV-004: a module of a recording's data broadcast is described by the numbers that name it, and its bytes are left out of the JSON the document describes")]
    public async Task AModuleOfADataBroadcastIsDescribedByTheNumbersThatNameIt()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/videos/{id}/data-broadcast/modules/{tag}/{download}/{module}/{version}"]!["get"]!;

        Assert.Equal(
            ["id", "tag", "download", "module", "version"],
            operation["parameters"]!.AsArray().Select(parameter => parameter!["name"]!.GetValue<string>()).ToArray());
        Assert.All(operation["parameters"]!.AsArray(), parameter => Assert.Equal("path", parameter!["in"]!.GetValue<string>()));
        Assert.Equal(
            ["200", "304", "400", "401", "404"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Null(operation["responses"]!["200"]!["content"]);
        Assert.Contains("0x02", operation["summary"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-BD-013: a transmission to a broadcaster's server is described with what a document sends and the result it reads")]
    public async Task ATransmissionIsDescribedWithWhatADocumentSendsAndTheResultItReads()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/live/{networkId}-{serviceId}/data-broadcast/transmit"]!["post"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["networkId", "serviceId"],
            operation["parameters"]!.AsArray().Select(parameter => parameter!["name"]!.GetValue<string>()).ToArray());
        Assert.Equal(
            ["200", "400", "401", "403", "404", "500"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["uri", "text", "charset"],
            schemas["TransmitDataBroadcastRequest"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.False(schemas["TransmitDataBroadcastRequest"]!["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(
            ["result", "httpStatus", "body"],
            schemas["DataBroadcastTransmissionResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "BR-BD-014: the receiver's identifier is described as the card's CA system and its ID, and the ways it is kept back")]
    public async Task TheReceiverIdIsDescribedAsTheCardsCaSystemAndItsId()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/live/{networkId}-{serviceId}/data-broadcast/receiver-id"]!["get"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["networkId", "serviceId"],
            operation["parameters"]!.AsArray().Select(parameter => parameter!["name"]!.GetValue<string>()).ToArray());
        Assert.Equal(
            ["200", "400", "401", "403", "404", "500", "503"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["caSystemId", "cardId"],
            schemas["DataBroadcastReceiverIdResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "FR-015: an AIT is described as the applications it names, read from the address in the query")]
    public async Task AnAitIsDescribedAsTheApplicationsItNames()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/live/{networkId}-{serviceId}/data-broadcast/ait"]!["get"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["networkId:path", "serviceId:path", "uri:query"],
            operation["parameters"]!.AsArray()
                .Select(parameter => $"{parameter!["name"]!.GetValue<string>()}:{parameter["in"]!.GetValue<string>()}")
                .ToArray());
        Assert.Equal(
            ["200", "400", "401", "403", "404", "500", "502"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["orgId", "appId", "controlCode", "entryUrl", "profile", "boundary"],
            schemas["HybridcastApplicationResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["permissionBitmap", "managedUrls"],
            schemas["HybridcastBoundaryResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "BR-BA-004: starting an application is described with what it is started by and the ticket and path its frame opens")]
    public async Task StartingAnApplicationIsDescribed()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/live/{networkId}-{serviceId}/data-broadcast/app/ticket"]!["post"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["200", "400", "401", "403", "404", "429", "500", "502"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["ait", "orgId", "appId", "receiverScript"],
            schemas["StartHybridcastRequest"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.False(schemas["StartHybridcastRequest"]!["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(
            ["inTheClear", "lapsesAt", "entryUrl", "address"],
            schemas["HybridcastTicketResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "BR-BD-013: a fetch from a broadcaster's server names the address in the query, and its bytes are left out of the JSON the document describes")]
    public async Task AFetchNamesTheAddressInTheQuery()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/live/{networkId}-{serviceId}/data-broadcast/fetch"]!["get"]!;
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["networkId:path", "serviceId:path", "uri:query"],
            operation["parameters"]!.AsArray()
                .Select(parameter => $"{parameter!["name"]!.GetValue<string>()}:{parameter["in"]!.GetValue<string>()}")
                .ToArray());
        Assert.Equal(
            ["200", "400", "401", "403", "404", "500", "502"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Null(operation["responses"]!["200"]!["content"]);
        Assert.Equal(
            ["result", "httpStatus"],
            schemas["DataBroadcastFetchFailureResponder"]!["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
    }

    [Fact(DisplayName = "BR-CD-009: the kinds a chapter of the plan can be are spelled in the document the way the plan spells them, an opening and an ending added after the programme and a break")]
    public async Task TheKindsAChapterCanBeAreSpelledInTheDocumentTheWayThePlanSpellsThem()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode kind = document["components"]!["schemas"]!["ChapterKind"]!;

        Assert.Equal("string", kind["type"]!.GetValue<string>());
        Assert.Equal(
            ["programme", "break", "opening", "ending"],
            kind["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
    }

    [Fact(DisplayName = "BR-NT-004: a rule set is described with the thirteen kinds it chooses among, and a delivery with all sixteen a notice can be")]
    public async Task ARuleSetIsDescribedWithTheKindsItChoosesAmong()
    {
        string[] chosen =
        [
            "recordingStarted",
            "recordingCompleted",
            "recordingTruncated",
            "recordingFailed",
            "encodeStarted",
            "encodeCompleted",
            "encodeFailed",
            "reservationCompeting",
            "reservationMissed",
            "programmeMoved",
            "qualityIncidentDetected",
            "qualityIncidentResolved",
            "deviceDisconnected",
        ];
        string[] ofAProgrammeAskedFor = ["programmeStarting", "watchedProgrammeMoved", "watchedProgrammeGone"];
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.All(
            (string[])["CreateNotificationRuleRequest", "ReviseNotificationRuleRequest", "NotificationRuleResponder"],
            described => Assert.Equal(chosen, Values(schemas[described]!["properties"]!["events"]!["items"]!)));
        Assert.Equal([.. chosen, .. ofAProgrammeAskedFor], Values(schemas["NoticeKind"]!));
        Assert.Equal(
            "#/components/schemas/NoticeKind",
            schemas["NotificationDeliveryResponder"]!["properties"]!["kind"]!["$ref"]!.GetValue<string>());

        static string[] Values(JsonNode described)
            => [.. described["enum"]!.AsArray().Select(value => value!.GetValue<string>())];
    }

    [Fact(DisplayName = "BR-NT-008: a browser is registered by a name, its endpoint and its two keys and given another subscription by the endpoint and the keys, and the key notices are signed with is read as one string")]
    public async Task ABrowserIsRegisteredByItsNameItsEndpointAndItsTwoKeys()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonNode paths = document["paths"]!;

        Assert.Equal(["name", "endpoint", "keys"], Named(schemas["CreatePushSubscriptionRequest"]!));
        Assert.Equal(["endpoint", "keys"], Named(schemas["ReplacePushSubscriptionRequest"]!));
        Assert.Equal(["p256dh", "auth"], Named(schemas["PushKeysRequest"]!));
        Assert.Equal(["publicKey"], Named(schemas["PushKeyResponder"]!));
        Assert.Equal("string", schemas["PushKeyResponder"]!["properties"]!["publicKey"]!["type"]!.GetValue<string>());
        Assert.Equal(
            ["200", "401", "409", "500"],
            Answers(paths["/api/notifications/push/key"]!["get"]!));
        Assert.Equal(
            ["200", "201", "400", "401", "409", "500"],
            Answers(paths["/api/notifications/push/subscriptions"]!["post"]!));
        Assert.Equal(
            ["200", "400", "401", "404", "409", "500"],
            Answers(paths["/api/notifications/push/subscriptions/{destinationId}"]!["put"]!));
        Assert.Equal(
            ["destinationId:path:uuid"],
            paths["/api/notifications/push/subscriptions/{destinationId}"]!["put"]!["parameters"]!.AsArray()
                .Select(parameter => $"{parameter!["name"]!.GetValue<string>()}:{parameter["in"]!.GetValue<string>()}:{parameter["schema"]!["format"]!.GetValue<string>()}")
                .ToArray());
        Assert.All(
            (string[])["/api/notifications/push/subscriptions", "/api/notifications/push/subscriptions/{destinationId}"],
            path => Assert.All(
                paths[path]!.AsObject().SelectMany(operation => operation.Value!["responses"]!.AsObject())
                    .Where(answer => answer.Value!["content"] is not null),
                answer => Assert.Equal(
                    "#/components/schemas/BaseResponderOfNotificationDestinationResponder",
                    answer.Value!["content"]!["application/json"]!["schema"]!["$ref"]!.GetValue<string>())));

        static string[] Named(JsonNode described)
            => [.. described["properties"]!.AsObject().Select(entry => entry.Key)];

        static string[] Answers(JsonNode operation)
            => [.. operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal)];
    }

    [Fact(DisplayName = "BR-NA-003: a destination is described by its kind, one of slack, discord and push, the end of what it is told apart by and the fingerprint a browser's has, and by nothing a notice is sent with")]
    public async Task ADestinationIsDescribedByItsKindAndItsFingerprintAndByNothingANoticeIsSentWith()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;
        JsonNode destination = schemas["NotificationDestinationResponder"]!;

        Assert.Equal(
            ["id", "name", "kind", "tail", "fingerprint", "enabled", "readable", "lastResultAt", "lastFailure", "createdAt", "changedAt"],
            destination["properties"]!.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Equal(
            ["null", "string"],
            destination["properties"]!["fingerprint"]!["type"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.Equal(
            "#/components/schemas/WebhookTarget",
            destination["properties"]!["kind"]!["$ref"]!.GetValue<string>());
        Assert.Equal(
            ["slack", "discord", "push"],
            schemas["WebhookTarget"]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray());
        Assert.All(
            (string[])["CreatePushSubscriptionRequest", "ReplacePushSubscriptionRequest", "PushKeysRequest", "PushKeyResponder", "NotificationDestinationResponder"],
            described =>
            {
                string written = schemas[described]!.ToJsonString();

                Assert.DoesNotContain("\"example", written, StringComparison.Ordinal);
                Assert.DoesNotContain("\"default\"", written, StringComparison.Ordinal);
                Assert.DoesNotContain("https://", written, StringComparison.Ordinal);
            });
    }

    [Fact(DisplayName = "what queues a job names the recording alone, and says whether the artefact is to be made again")]
    public async Task WhatQueuesAJobSaysWhetherTheArtefactIsToBeMadeAgain()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode properties = document["components"]!["schemas"]!["QueueEncodeJobRequest"]!["properties"]!;

        Assert.Equal(
            ["recordingId", "makeItAgain"],
            properties.AsObject().Select(entry => entry.Key).ToArray());
        Assert.Contains("boolean", properties["makeItAgain"]!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheEnvelopeIsDescribedRatherThanLeftOpaque()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        JsonNode envelope = document["components"]!["schemas"]!["BaseResponderOfDriverStatusResponder"]!;
        string[] properties = envelope["properties"]!.AsObject().Select(entry => entry.Key).ToArray();

        Assert.Equal(["status", "message", "data"], properties);
        Assert.Equal("boolean", envelope["properties"]!["status"]!["type"]!.GetValue<string>());
        Assert.Equal("string", envelope["properties"]!["message"]!["type"]!.GetValue<string>());
    }

    [Fact(DisplayName = "9.3: every way of the storage surface is described with the answers it gives — the list, starting a disk, its switch, the destination, weighing, asking for, stopping and forgetting moves")]
    public async Task EveryWayOfTheStorageSurfaceIsDescribedWithItsAnswers()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);

        Assert.Equal(
            [
                "GET /api/storage getStorage 200 401 500 502 503",
                "GET /api/storage/disks listStorageDisks 200 401 500 502 503",
                "POST /api/storage/disks useStorageDisk 200 400 401 404 409 500 502 503",
                "POST /api/storage/moves askRecordingMoves 202 400 401 404 409 500 502 503",
                "POST /api/storage/moves/forget forgetRecordingMoves 200 400 401 404 500",
                "POST /api/storage/moves/plan planRecordingMoves 200 400 401 404 409 500 502 503",
                "POST /api/storage/moves/stop stopRecordingMoves 200 400 401 404 500",
                "PUT /api/storage/destination putStorageDestination 200 400 401 404 409 500",
                "PUT /api/storage/disks/{name} switchStorageDisk 200 400 401 404 409 500 502 503",
            ],
            Described(document, "/api/storage"));
    }

    private static string[] Described(JsonNode document, string under)
        =>
        [
            .. ServedOpenApi.Operations(document)
                .Where(operation => operation.Path.StartsWith(under, StringComparison.Ordinal))
                .Select(operation => string.Join(
                    ' ',
                    [
                        operation.Method.ToUpperInvariant(),
                        operation.Path,
                        operation.Value["operationId"]!.GetValue<string>(),
                        .. operation.Value["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal),
                    ]))
                .Order(StringComparer.Ordinal),
        ];

    [Fact(DisplayName = "9.3: what the storage surface takes and answers is described field by field")]
    public async Task WhatTheStorageSurfaceTakesAndAnswersIsDescribedFieldByField()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["canFind", "fixed", "next", "disks"], Fields(schemas, "StorageDisksResponder"));
        Assert.Equal(
            [
                "name", "folder", "inUse", "state", "reason", "freeBytes", "totalBytes", "recordings", "recordingBytes",
                "recordingsInFlight", "move",
            ],
            Fields(schemas, "StorageDiskResponder"));
        Assert.Equal(["to", "total", "done", "failed", "state", "stopping"], Fields(schemas, "StorageDiskMoveResponder"));
        Assert.All(
            (string[])["state", "stopping"],
            field => Assert.False(string.IsNullOrWhiteSpace(
                (string?)schemas["StorageDiskMoveResponder"]!["properties"]![field]!["description"])));
        Assert.Equal(["fixed", "next"], Fields(schemas, "StorageDestinationResponder"));
        Assert.Equal(["asked", "targets"], Fields(schemas, "RecordingMovePlanResponder"));
        Assert.Equal(["name", "folder", "freeBytes", "count", "bytes", "shortBytes"], Fields(schemas, "RecordingMoveTargetResponder"));
        Assert.Equal(["to", "total", "alreadyThere"], Fields(schemas, "RecordingMovesAskedResponder"));
        Assert.Equal(["from", "stopped"], Fields(schemas, "RecordingMovesStoppedResponder"));
        Assert.Equal(["refusal"], Fields(schemas, "StorageRefusedResponder"));
        Assert.Equal(["folder"], Fields(schemas, "UseStorageDiskRequest"));
        Assert.Equal(["inUse"], Fields(schemas, "SwitchStorageDiskRequest"));
        Assert.Equal(["fixed"], Fields(schemas, "PutStorageDestinationRequest"));
        Assert.Equal(["from", "ids"], Fields(schemas, "PlanRecordingMovesRequest"));
        Assert.Equal(["from", "ids", "to"], Fields(schemas, "AskRecordingMovesRequest"));
        Assert.Equal(["from", "ids"], Fields(schemas, "StopRecordingMovesRequest"));
        Assert.Equal(["from", "ids"], Fields(schemas, "ForgetRecordingMovesRequest"));
        Assert.Equal(["from", "forgotten"], Fields(schemas, "RecordingMovesForgottenResponder"));
    }

    [Fact(DisplayName = "7.4, 9.3: what a move waits for as a use is described as an encode of the recording or a job that reads it, and playing the recording, which holds no move, is described as holding none")]
    public async Task WhatAMoveWaitsForAsAUseIsDescribedAsWhatHoldsIt()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        string described = (string)document["components"]!["schemas"]!["StorageDiskMoveResponder"]!["properties"]!["state"]!["description"]!;

        Assert.All(
            (string[])["an encode", "pictures", "captions", "data broadcast", "segments", "Playing a recording does not hold its move"],
            word => Assert.Contains(word, described, StringComparison.Ordinal));
        Assert.DoesNotContain("or played", described, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "7.4, 9.3: what a move waits for as a disk is described as one that is away, one the app does not see and one that keeps the old file")]
    public async Task WhatAMoveWaitsForAsADiskIsDescribedAsWhatHoldsIt()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        string described = (string)document["components"]!["schemas"]!["StorageDiskMoveResponder"]!["properties"]!["state"]!["description"]!;

        Assert.All(
            (string[])["a disk that is away", "that the app does not see", "that does not let go of the old file"],
            word => Assert.Contains(word, described, StringComparison.Ordinal));
    }

    [Theory(DisplayName = "9.3: how many recordings one plan, move, stop or forgetting may name is described as at least one and at most 1000")]
    [InlineData("PlanRecordingMovesRequest")]
    [InlineData("AskRecordingMovesRequest")]
    [InlineData("StopRecordingMovesRequest")]
    [InlineData("ForgetRecordingMovesRequest")]
    public async Task HowManyRecordingsMayBeNamedIsDescribed(string request)
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode ids = document["components"]!["schemas"]![request]!["properties"]!["ids"]!;

        Assert.Equal((1, 1000), (ids["minItems"]!.GetValue<int>(), ids["maxItems"]!.GetValue<int>()));
    }

    [Fact(DisplayName = "10: every state, reason and refusal a screen of disks shows is described as a value — the four marks, why a disk cannot be switched on, how a move stands and why an asking was refused")]
    public async Task EveryStateReasonAndRefusalAScreenOfDisksShowsIsDescribedAsAValue()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(["inUse", "notInUse", "missing", "notWritable"], Values(schemas, "DiskState"));
        Assert.Equal(
            [
                "noRoomLeft", "notWritable", "unmeasured", "sharesADisk", "insideAnotherPlace", "nameUsedTwice", "folderTaken",
                "filesUpTo4GB", "hiddenFromTheApp", "other", "nameReserved", "absent",
            ],
            Values(schemas, "DiskReason"));
        Assert.Equal(
            [
                "moving", "waitingForRecording", "ended", "waitingForAStart", "waitingForDisk", "waitingForUse",
                "waitingForCheck", "waitingForAnotherMove",
            ],
            Values(schemas, "DiskMoveState"));
        Assert.Equal(
            [
                "noSuchDisk", "noSuchRecording", "cannotBeUsed", "lastOne", "noRoom", "anotherTarget", "notSupported",
                "driverRefused", "driverUnreachable", "beingDiscarded",
            ],
            Values(schemas, "StorageRefusal"));
    }

    [Fact(DisplayName = "9.3: a recording's own answer describes its move — where to, whether it waits, moves or failed, and why it failed as a value")]
    public async Task ARecordingsOwnAnswerDescribesItsMove()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode schemas = document["components"]!["schemas"]!;

        Assert.Equal(
            ["recording", "reconciliation", "interruptions", "positions", "move"],
            Fields(schemas, "RecordingDetailResponder"));
        Assert.Equal(["to", "state", "reason", "from", "stopping"], Fields(schemas, "RecordingMoveResponder"));
        Assert.Equal(["to", "state", "from"], Fields(schemas, "RecordingMoveMarkResponder"));
        Assert.Equal(
            (string?)schemas["RecordingMoveResponder"]!["properties"]!["from"]!["description"],
            (string?)schemas["RecordingMoveMarkResponder"]!["properties"]!["from"]!["description"]);
        Assert.Equal(["waiting", "moving", "failed"], Values(schemas, "RecordingMoveState"));
        Assert.Equal(
            [
                "noRoomLeft", "sourceMissing", "targetHoldsAnotherFile", "targetNotInPlace", "mismatch", "copyFailed",
                "moveUnderWay", "diskIsRecording", "recordingNotOnEitherDisk", "other", "absent",
            ],
            Values(schemas, "RecordingMoveFailure"));
    }

    [Fact(DisplayName = "9.3: weighing, asking for, stopping and forgetting moves each take a body, and none of them is a deletion")]
    public async Task WeighingAskingForAndStoppingMovesEachTakeABody()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode paths = document["paths"]!;

        foreach (string path in new[] { "/api/storage/moves", "/api/storage/moves/plan", "/api/storage/moves/stop", "/api/storage/moves/forget" })
        {
            Assert.NotNull(paths[path]!["post"]!["requestBody"]!["content"]!["application/json"]);
            Assert.Null(paths[path]!["delete"]);
        }
    }

    [Fact(DisplayName = "the driver's status is described as answered, refused for want of a session, or failed, and not as unavailable")]
    public async Task TheDriverStatusIsNotDescribedAsUnavailable()
    {
        JsonNode document = await ServedOpenApi.FetchAsync(factory);
        JsonNode operation = document["paths"]!["/api/driver/status"]!["get"]!;

        Assert.Equal(
            ["200", "401", "500"],
            operation["responses"]!.AsObject().Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task BothEndpointsAnswerInTheMediaTypeTheDocumentPromises()
    {
        using HttpClient anonymous = factory.CreateClient();
        using HttpClient authenticated = factory.CreateAuthenticatedClient();

        using HttpResponseMessage health = await anonymous.GetAsync(new Uri("/api/health", UriKind.Relative));
        using HttpResponseMessage status = await authenticated.GetAsync(
            new Uri("/api/driver/status", UriKind.Relative)
        );

        Assert.Equal("application/json", health.Content.Headers.ContentType?.MediaType);
        Assert.Equal("application/json", status.Content.Headers.ContentType?.MediaType);
    }

    private static string[] Fields(JsonNode schemas, string name)
        => [.. schemas[name]!["properties"]!.AsObject().Select(entry => entry.Key)];

    private static string[] Values(JsonNode schemas, string name)
        => [.. schemas[name]!["enum"]!.AsArray().Select(value => value?.GetValue<string>() ?? "absent")];
}

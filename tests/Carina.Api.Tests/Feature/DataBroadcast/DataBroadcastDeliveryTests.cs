using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Infrastructure.DataBroadcast;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Api.Tests.Feature.DataBroadcast;

[Trait("Category", "Feature")]
public sealed class DataBroadcastDeliveryTests
{
    [Fact(DisplayName = "BR-BD-006: on the recording itself the catalog places every version and event at its moment less where the file's clock begins")]
    public async Task OnTheRecordingItselfEveryVersionAndEventIsAtItsMomentLessWhereTheClockBegins()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();

        using HttpResponseMessage answer = await feature.CatalogAsync(recording, "?source=recording");
        JsonElement catalog = await DataBroadcastFeature.DataOfAsync(answer);

        Assert.Equal(
            ["entryTag", "autoStart", "startup", "incomplete", "carousels", "events"],
            catalog.EnumerateObject().Select(property => property.Name));
        Assert.Equal(
            (DataBroadcastFeature.Entry, true, "/40/0000/startup.bml", false),
            (catalog.GetProperty("entryTag").GetInt32(), catalog.GetProperty("autoStart").GetBoolean(), catalog.GetProperty("startup").GetString(), catalog.GetProperty("incomplete").GetBoolean()));
        Assert.Equal(
            [(DataBroadcastFeature.Entry, DataBroadcastFeature.Download), (DataBroadcastFeature.Other, 9u)],
            catalog.GetProperty("carousels").EnumerateArray().Select(carousel => (carousel.GetProperty("tag").GetInt32(), carousel.GetProperty("downloadId").GetUInt32())));
        Assert.Equal(["0/1 0-10", "0/2 10-1784.5", "2/1 684.5-1784.5"], DataBroadcastFeature.Versions(catalog, DataBroadcastFeature.Entry));
        Assert.Equal(["1/1 0-1784.5"], DataBroadcastFeature.Versions(catalog, DataBroadcastFeature.Other));
        Assert.Equal([5.0, 784.5], DataBroadcastFeature.Moments(catalog));
        Assert.Equal("no-store, private", answer.Headers.CacheControl?.ToString());

        JsonElement message = catalog.GetProperty("events")[0];
        Assert.Equal(
            ["group", "id", "type", "immediate", "atSec", "privateData", "componentTag"],
            message.EnumerateObject().Select(property => property.Name));
        Assert.Equal((1, 2, 1, true), (message.GetProperty("group").GetInt32(), message.GetProperty("id").GetInt32(), message.GetProperty("type").GetInt32(), message.GetProperty("immediate").GetBoolean()));
        Assert.Equal(new byte[] { 0x0A, 0x0B }, message.GetProperty("privateData").GetBytesFromBase64());
        Assert.False(catalog.GetProperty("events")[1].GetProperty("immediate").GetBoolean());
        Assert.Equal(
            [DataBroadcastFeature.Entry, DataBroadcastFeature.EventStream],
            catalog.GetProperty("events").EnumerateArray().Select(each => each.GetProperty("componentTag").GetInt32()));
    }

    [Fact(DisplayName = "BR-BD-005: a record kept before event messages named their streams answers each event with no stream")]
    public async Task ARecordKeptBeforeEventsNamedTheirStreamsAnswersEachWithNoStream()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        string kept = new DataBroadcastShelf(feature.Settings, NullLogger<DataBroadcastShelf>.Instance).PathOf(recording.Id)!;
        byte[] whole = await File.ReadAllBytesAsync(kept);
        IReadOnlyList<EventMessage> events = DataBroadcastFeature.Record().Events;
        int eventsAt = whole.Length - DataBroadcastRecord.EventCountBytes - (int)events.Sum(message => message.Bytes);
        List<byte> older = [.. whole[..eventsAt], .. whole[eventsAt..(eventsAt + DataBroadcastRecord.EventCountBytes)]];

        foreach (EventMessage message in events)
        {
            EventMessage untagged = new(message.Group, message.Id, message.MessageType, message.Timing, message.FiresAt, message.PrivateData);
            byte[] written = new byte[untagged.Bytes];
            DataBroadcastFrames.WriteEvent(untagged, untagged.FiresAt, written);
            older.AddRange(written);
        }

        older[9] = 0x02;
        await File.WriteAllBytesAsync(kept, [.. older]);

        JsonElement catalog = await DataBroadcastFeature.DataOfAsync(await feature.CatalogAsync(recording, "?source=recording"));

        Assert.Equal([5.0, 784.5], DataBroadcastFeature.Moments(catalog));
        Assert.All(catalog.GetProperty("events").EnumerateArray(), each => Assert.Equal(JsonValueKind.Null, each.GetProperty("componentTag").ValueKind));
    }

    [Fact(DisplayName = "BR-BD-006: on the artefact every version and event is at its moment less the job's shift, so the same scene has the same second on both files")]
    public async Task OnTheArtefactEveryMomentIsLessTheJobsShiftAndAgreesWithTheRecording()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        feature.Encoded(recording, DataBroadcastFeature.Timeline);

        using HttpResponseMessage onTheArtefact = await feature.CatalogAsync(recording, "?source=artefact");
        using HttpResponseMessage onTheRecording = await feature.CatalogAsync(recording, "?source=recording");
        JsonElement artefact = await DataBroadcastFeature.DataOfAsync(onTheArtefact);
        JsonElement itself = await DataBroadcastFeature.DataOfAsync(onTheRecording);

        Assert.Equal(["0/1 0-9.5", "0/2 9.5-600"], DataBroadcastFeature.Versions(artefact, DataBroadcastFeature.Entry));
        Assert.Equal([4.5], DataBroadcastFeature.Moments(artefact));
        Assert.Equal(
            DataBroadcastFeature.Moments(itself)[0] - 0.5,
            DataBroadcastFeature.Moments(artefact)[0]);
        Assert.Equal(
            itself.GetProperty("carousels")[0].GetProperty("versions")[1].GetProperty("fromSec").GetDouble() - 0.5,
            artefact.GetProperty("carousels")[0].GetProperty("versions")[1].GetProperty("fromSec").GetDouble(),
            3);
    }

    [Fact(DisplayName = "BR-BD-006: from a later second only the versions still running there and the events firing there or later are given")]
    public async Task FromALaterSecondOnlyWhatRunsThereOrLaterIsGiven()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();

        using HttpResponseMessage answer = await feature.CatalogAsync(recording, "?source=recording&from=10.5");
        JsonElement catalog = await DataBroadcastFeature.DataOfAsync(answer);

        Assert.Equal(["0/2 10-1784.5", "2/1 684.5-1784.5"], DataBroadcastFeature.Versions(catalog, DataBroadcastFeature.Entry));
        Assert.Equal([784.5], DataBroadcastFeature.Moments(catalog));
    }

    [Fact(DisplayName = "BR-BA-001: each version is as large as the module surface answers it, and that answer is the side channel's module byte for byte")]
    public async Task EachModuleIsTheSideChannelsModuleByteForByte()
    {
        await using DataBroadcastFeature feature = new();
        DataBroadcastRecord record = DataBroadcastFeature.Record();
        Recording recording = await feature.MadeAsync(record);
        JsonElement catalog = await DataBroadcastFeature.DataOfAsync(await feature.CatalogAsync(recording, "?source=recording"));

        foreach (RecordedCarousel carousel in record.Carousels)
        {
            foreach (ModuleVersion version in carousel.Versions)
            {
                using HttpResponseMessage answer = await feature.ModuleAsync(recording, $"{carousel.Tag}/{carousel.DownloadId}/{version.ModuleId}/{version.Version}");
                byte[] body = await answer.Content.ReadAsByteArrayAsync();
                JsonElement listed = catalog.GetProperty("carousels").EnumerateArray()
                    .Single(each => each.GetProperty("tag").GetInt32() == carousel.Tag)
                    .GetProperty("versions").EnumerateArray()
                    .Single(each => each.GetProperty("id").GetInt32() == version.ModuleId && each.GetProperty("version").GetInt32() == version.Version);

                Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
                Assert.Equal(DataBroadcastFrames.ModulePayload(version), body);
                Assert.Equal(DataBroadcastFrames.ModuleKind, body[0]);
                Assert.Equal(body.Length, listed.GetProperty("size").GetInt64());
                Assert.Equal("application/octet-stream", answer.Content.Headers.ContentType?.MediaType);
                Assert.Equal((true, true, false, null), (answer.Headers.CacheControl!.Private, answer.Headers.CacheControl.NoCache, answer.Headers.CacheControl.NoStore, answer.Headers.CacheControl.MaxAge));
                Assert.False(answer.Headers.ETag!.IsWeak);
            }
        }
    }

    [Fact(DisplayName = "BR-BA-001: a module asked for again with the tag it was answered with is not sent again")]
    public async Task AModuleAskedForAgainWithItsTagIsNotSentAgain()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        using HttpResponseMessage first = await feature.ModuleAsync(recording, "64/7/0/1");
        EntityTagHeaderValue tag = first.Headers.ETag!;

        using HttpResponseMessage again = await feature.ModuleAsync(recording, "64/7/0/1", ifNoneMatch: tag.Tag);
        using HttpResponseMessage otherwise = await feature.ModuleAsync(recording, "64/7/0/1", ifNoneMatch: "\"another\"");

        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
        Assert.Empty(await again.Content.ReadAsByteArrayAsync());
        Assert.Equal(tag, again.Headers.ETag);
        Assert.True(again.Headers.CacheControl!.NoCache);
        Assert.Equal(HttpStatusCode.OK, otherwise.StatusCode);
        Assert.Equal(tag, otherwise.Headers.ETag);
    }

    [Fact(DisplayName = "BR-BA-001: a record taken again answers its modules under another tag, so what was held before is sent again")]
    public async Task ARecordTakenAgainAnswersItsModulesUnderAnotherTag()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        using HttpResponseMessage before = await feature.ModuleAsync(recording, "64/7/0/1");
        EntityTagHeaderValue held = before.Headers.ETag!;

        recording.DataBroadcastAgain();
        recording.DataBroadcastTaken(3, RecordingFeature.Noon.AddHours(5));
        await new DataBroadcastShelf(feature.Settings, NullLogger<DataBroadcastShelf>.Instance).KeepAsync(recording.Id, DataBroadcastFeature.Record(), CancellationToken.None);

        using HttpResponseMessage after = await feature.ModuleAsync(recording, "64/7/0/1", ifNoneMatch: held.Tag);

        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.NotEqual(held, after.Headers.ETag);
        Assert.Equal(await before.Content.ReadAsByteArrayAsync(), await after.Content.ReadAsByteArrayAsync());
    }

    [Theory(DisplayName = "BR-BA-001: a module the record does not hold is not found, and the refusal is never held")]
    [InlineData("64/7/0/3")]
    [InlineData("64/8/0/1")]
    [InlineData("80/7/0/1")]
    [InlineData("64/7/5/1")]
    public async Task AModuleTheRecordDoesNotHoldIsNotFound(string module)
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();

        using HttpResponseMessage answer = await feature.ModuleAsync(recording, module);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        Assert.Equal("no-store, private", answer.Headers.CacheControl?.ToString());
    }

    [Theory(DisplayName = "BR-BA-001: a module asked for by numbers no carousel, download, module or version can have is refused")]
    [InlineData("256/7/0/1")]
    [InlineData("-1/7/0/1")]
    [InlineData("64/4294967296/0/1")]
    [InlineData("64/7/65536/1")]
    [InlineData("64/7/0/256")]
    [InlineData("64/seven/0/1")]
    public async Task AModuleAskedForByNumbersNothingCanHaveIsRefused(string module)
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();

        using HttpResponseMessage answer = await feature.ModuleAsync(recording, module);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: a record still being taken is refused as coming, and so are its modules not found")]
    public async Task ARecordStillBeingTakenIsComing()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = feature.Ended();

        using HttpResponseMessage catalog = await feature.CatalogAsync(recording);
        using HttpResponseMessage module = await feature.ModuleAsync(recording, "64/7/0/1");

        Assert.Equal(HttpStatusCode.Conflict, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, module.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: a record the row says is made with nothing on the shelf is coming, as it is taken again")]
    public async Task ARecordMadeWithNothingOnTheShelfIsComing()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync(onTheShelf: false);

        using HttpResponseMessage answer = await feature.CatalogAsync(recording, "?source=recording");

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal(DataBroadcastState.Made, recording.DataBroadcastState);
    }

    [Fact(DisplayName = "BR-BS-001: a record that failed with tries left is coming, and one that failed every try is not found")]
    public async Task ARecordThatFailedIsComingWhileTriesAreLeftAndThenNotFound()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = feature.Ended();
        recording.DataBroadcastFailed(RecordingFeature.Noon.AddHours(1));

        using HttpResponseMessage once = await feature.CatalogAsync(recording);

        recording.DataBroadcastAgain();
        recording.DataBroadcastFailed(RecordingFeature.Noon.AddHours(2));
        recording.DataBroadcastAgain();
        recording.DataBroadcastFailed(RecordingFeature.Noon.AddHours(3));

        using HttpResponseMessage everyTry = await feature.CatalogAsync(recording);

        Assert.Equal(HttpStatusCode.Conflict, once.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, everyTry.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: a recording with no data broadcast is not found, and nor are its modules")]
    public async Task ARecordingWithNoDataBroadcastIsNotFound()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = feature.Ended();
        recording.DataBroadcastTaken(0, RecordingFeature.Noon.AddHours(1));
        await new DataBroadcastShelf(feature.Settings, NullLogger<DataBroadcastShelf>.Instance).KeepAsync(recording.Id, DataBroadcastFeature.Record(), CancellationToken.None);

        using HttpResponseMessage catalog = await feature.CatalogAsync(recording);
        using HttpResponseMessage module = await feature.ModuleAsync(recording, "64/7/0/1");

        Assert.Equal(HttpStatusCode.NotFound, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, module.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: a record whose head reads and whose body does not is not found")]
    public async Task ARecordWhoseHeadReadsAndWhoseBodyDoesNotIsNotFound()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        string kept = new DataBroadcastShelf(feature.Settings, NullLogger<DataBroadcastShelf>.Instance).PathOf(recording.Id)!;
        byte[] whole = await File.ReadAllBytesAsync(kept);
        await File.WriteAllBytesAsync(kept, whole[..^3]);

        using HttpResponseMessage answer = await feature.CatalogAsync(recording, "?source=recording");

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
    }

    [Fact(DisplayName = "BR-BA-001: the catalog is read without the resources, so a record whose resources are spoilt still gives it, while the spoilt module is not found")]
    public async Task TheCatalogIsReadWithoutTheResources()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        string kept = new DataBroadcastShelf(feature.Settings, NullLogger<DataBroadcastShelf>.Instance).PathOf(recording.Id)!;
        byte[] whole = await File.ReadAllBytesAsync(kept);
        int kind = DataBroadcastRecordFormat.HeaderLength + RecordedCarousel.HeaderBytes + ModuleVersion.HeaderBytes + sizeof(ushort) + "startup.bml".Length;
        Assert.Equal(1, whole[kind]);
        whole[kind] = 0x7F;
        await File.WriteAllBytesAsync(kept, whole);

        using HttpResponseMessage catalog = await feature.CatalogAsync(recording, "?source=recording");
        using HttpResponseMessage spoilt = await feature.ModuleAsync(recording, "64/7/0/1");
        using HttpResponseMessage sound = await feature.ModuleAsync(recording, "64/7/0/2");

        Assert.Equal(["0/1 0-10", "0/2 10-1784.5", "2/1 684.5-1784.5"], DataBroadcastFeature.Versions(await DataBroadcastFeature.DataOfAsync(catalog), DataBroadcastFeature.Entry));
        Assert.Equal(HttpStatusCode.NotFound, spoilt.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sound.StatusCode);
    }

    [Fact(DisplayName = "BR-BD-006: an artefact made from a file whose clock began elsewhere has no data broadcast placed over it, and the recording itself still does")]
    public async Task AnArtefactWhoseClockDisagreesHasNoDataBroadcastOverIt()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();
        feature.Encoded(recording, new EncodeTimeline(DataBroadcastFeature.FileBegins + TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(0.5), null, null));

        using HttpResponseMessage overTheArtefact = await feature.CatalogAsync(recording, "?source=artefact");
        using HttpResponseMessage overTheRecording = await feature.CatalogAsync(recording, "?source=recording");

        Assert.Equal(HttpStatusCode.NotFound, overTheArtefact.StatusCode);
        Assert.Equal(HttpStatusCode.OK, overTheRecording.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: with nowhere to keep records there is no data broadcast")]
    public async Task WithNowhereToKeepRecordsThereIsNone()
    {
        await using DataBroadcastFeature feature = new(anywhereToKeepThem: false);
        Recording recording = feature.Ended();
        recording.DataBroadcastTaken(3, RecordingFeature.Noon.AddHours(1));

        using HttpResponseMessage answer = await feature.CatalogAsync(recording);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
    }

    [Theory(DisplayName = "the catalog asked from something that is not a second, a source or a decoding is refused")]
    [InlineData("?from=-1")]
    [InlineData("?from=soon")]
    [InlineData("?from=NaN")]
    [InlineData("?source=elsewhere")]
    [InlineData("?decodes=vp9")]
    public async Task AskingForSomethingThatIsNotASecondASourceOrADecodingIsRefused(string query)
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();

        using HttpResponseMessage answer = await feature.CatalogAsync(recording, query);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: a recording nobody has is not found, nor are its modules")]
    public async Task ARecordingNobodyHasIsNotFound()
    {
        await using DataBroadcastFeature feature = new();
        string id = RecordingId.New().Wire;

        using HttpResponseMessage catalog = await feature.Client.GetAsync(new Uri($"/api/videos/{id}/data-broadcast", UriKind.Relative));
        using HttpResponseMessage module = await feature.Client.GetAsync(new Uri($"/api/videos/{id}/data-broadcast/modules/64/7/0/1", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, module.StatusCode);
    }

    [Fact(DisplayName = "BR-BS-001: a recording still being written is refused the way its plan is")]
    public async Task ARecordingStillBeingWrittenIsRefusedTheWayItsPlanIs()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = RecordingFeature.Begin(RecordingId.New());
        feature.Recordings.Recordings.Add(recording);

        using HttpResponseMessage answer = await feature.CatalogAsync(recording);

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
    }

    [Fact(DisplayName = "BR-BA-001: nobody without a session is answered the catalog or a module")]
    public async Task NobodyWithoutASessionIsAnswered()
    {
        await using DataBroadcastFeature feature = new();
        Recording recording = await feature.MadeAsync();

        using HttpResponseMessage catalog = await feature.CatalogAsync(recording, asking: feature.Stranger);
        using HttpResponseMessage module = await feature.ModuleAsync(recording, "64/7/0/1", feature.Stranger);

        Assert.Equal(HttpStatusCode.Unauthorized, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, module.StatusCode);
    }
}

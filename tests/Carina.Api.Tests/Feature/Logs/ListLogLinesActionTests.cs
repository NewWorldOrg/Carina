using System.Net;
using System.Text.Json;

using Carina.Domain.Encodings;
using Carina.Domain.Logs;
using Carina.Domain.Recordings;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class ListLogLinesActionTests
{
    [Fact(DisplayName = "FR-004, FR-005: the lines come newest first in the agreed shape, with their subjects labelled")]
    public async Task TheLinesComeNewestFirstInTheAgreedShape()
    {
        await using LogsFeature feature = new();
        RecordingId recording = RecordingId.New();
        EncodeJobId job = EncodeJobId.New();
        feature.Labels.Recordings[recording] = "Made-up Programme";
        feature.Labels.EncodeJobs[job] = new LogJobRecording(recording, "Made-up Programme");
        feature.Lines.Hold(
            Line(1, LogLevel.Information, at: LogsFeature.Noon),
            LogLine.Rehydrate(
                2,
                LogsFeature.Noon.AddMilliseconds(402),
                LogSource.Driver,
                LogLevel.Warning,
                "Made.Up.Descramblers",
                "The made-up card did not answer.",
                "System.TimeoutException: made up",
                [new LogSubject(LogSubjectKind.Recording, recording.Wire), new LogSubject(LogSubjectKind.EncodeJob, job.Wire)]));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs");

        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement data = body.GetProperty("data");
        Assert.False(data.GetProperty("more").GetBoolean());
        JsonElement[] lines = [.. data.GetProperty("lines").EnumerateArray()];
        Assert.Equal([2L, 1L], lines.Select(line => line.GetProperty("id").GetInt64()));
        Assert.Equal(
            $$"""{"id":2,"at":"2031-03-04T12:00:00.402Z","source":"driver","level":"warning","category":"Made.Up.Descramblers","message":"The made-up card did not answer.","exception":"System.TimeoutException: made up","subjects":[{"kind":"recording","id":"{{recording.Wire}}","label":"Made-up Programme","recordingId":null},{"kind":"encodeJob","id":"{{job.Value}}","label":"Made-up Programme","recordingId":"{{recording.Wire}}"}]}""",
            lines[0].GetRawText());
        Assert.Equal("[]", lines[1].GetProperty("subjects").GetRawText());
    }

    [Fact(DisplayName = "FR-004: a page of 50 is listed unless told otherwise, and more says older lines are left")]
    public async Task APageOfFiftyIsListedUnlessToldOtherwise()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold([.. Enumerable.Range(1, 51).Select(id => Line(id, LogLevel.Information))]);

        (_, JsonElement body) = await feature.GetAsync("/api/logs");

        JsonElement data = body.GetProperty("data");
        Assert.Equal(50, data.GetProperty("lines").GetArrayLength());
        Assert.True(data.GetProperty("more").GetBoolean());
    }

    [Fact(DisplayName = "FR-004: older lines are asked for before a line, and newer ones after it")]
    public async Task OlderLinesAreAskedForBeforeALineAndNewerOnesAfterIt()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold([.. Enumerable.Range(1, 9).Select(id => Line(id, LogLevel.Information))]);

        (_, JsonElement older) = await feature.GetAsync("/api/logs?before=5&limit=2");
        (_, JsonElement newer) = await feature.GetAsync("/api/logs?after=5&limit=2");

        Assert.Equal([4L, 3L], Ids(older).Ids);
        Assert.Equal([7L, 6L], Ids(newer).Ids);
        Assert.True(Ids(older).More && Ids(newer).More);
    }

    [Fact(DisplayName = "FR-004: a driver line stored late is listed under the time it was written, and the lines before it are the older ones by time")]
    public async Task ADriverLineStoredLateIsListedUnderItsTime()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            Line(1, LogLevel.Information, at: LogsFeature.Noon.AddSeconds(29)),
            Line(2, LogLevel.Information, at: LogsFeature.Noon.AddSeconds(31)),
            Line(3, LogLevel.Information, LogSource.Driver, at: LogsFeature.Noon.AddSeconds(30)),
            Line(4, LogLevel.Information, LogSource.Driver, at: LogsFeature.Noon.AddSeconds(30)));

        (_, JsonElement all) = await feature.GetAsync("/api/logs");
        (_, JsonElement older) = await feature.GetAsync("/api/logs?before=4&limit=1");
        (_, JsonElement arrived) = await feature.GetAsync("/api/logs?after=2");

        Assert.Equal([2L, 4L, 3L, 1L], Ids(all).Ids);
        Assert.Equal([3L], Ids(older).Ids);
        Assert.True(Ids(older).More);
        Assert.Equal([4L, 3L], Ids(arrived).Ids);
    }

    [Fact(DisplayName = "FR-004: lines asked for before a line no longer held come back as an empty last page")]
    public async Task LinesBeforeALineNoLongerHeldComeBackEmpty()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(Line(1, LogLevel.Information), Line(3, LogLevel.Information));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs?before=2");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(Ids(body).Ids);
        Assert.False(Ids(body).More);
    }

    [Fact(DisplayName = "FR-004: a page asked for above 200 is cut down to 200")]
    public async Task APageAskedForAboveTwoHundredIsCutDown()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold([.. Enumerable.Range(1, 201).Select(id => Line(id, LogLevel.Information))]);

        (_, JsonElement body) = await feature.GetAsync("/api/logs?limit=500");

        Assert.Equal(200, body.GetProperty("data").GetProperty("lines").GetArrayLength());
    }

    [Fact(DisplayName = "FR-004: lines are chosen by service, by several levels with errors keeping the critical ones, and by text in the message or category")]
    public async Task LinesAreChosenByServiceLevelsAndText()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            Line(1, LogLevel.Error, LogSource.Driver, "A tuner failed."),
            Line(2, LogLevel.Critical, LogSource.Driver, "Nothing else."),
            Line(3, LogLevel.Warning, LogSource.Driver, "A tuner was slow."),
            Line(4, LogLevel.Information, LogSource.Driver, "A tuner opened."),
            Line(5, LogLevel.Error, LogSource.Api, "A tuner failed."));

        (_, JsonElement levels) = await feature.GetAsync("/api/logs?source=driver&level=warning&level=error");
        (_, JsonElement texts) = await feature.GetAsync("/api/logs?source=Driver&level=Error&q=TUNER");

        Assert.Equal([3L, 2L, 1L], Ids(levels).Ids);
        Assert.Equal([1L], Ids(texts).Ids);
    }

    [Fact(DisplayName = "FR-004: a recording chooses the lines of both services written in its times and while its encode jobs ran, and the lines outside them that name it or its jobs")]
    public async Task ARecordingChoosesTheLinesOfBothServicesInItsTimes()
    {
        await using LogsFeature feature = new();
        RecordingId recording = RecordingId.New();
        feature.Recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", LogsFeature.Noon.AddMinutes(2), LogsFeature.Noon.AddMinutes(3));
        EncodeJob job = EncodeJob.Queue(EncodeJobId.New(), recording, EncodeProfileId.New(), EncodeDestinationId.New(), new OutputRoot("shelf"), LogsFeature.Noon);
        job.Start(LogsFeature.Noon.AddMinutes(10));
        job.Fail(EncodeFailure.FfmpegExitedNonZero, "made up", LogsFeature.Noon.AddMinutes(11));
        feature.Jobs.Jobs.Add(job);
        feature.Lines.Hold(
            Line(1, LogLevel.Information, at: LogsFeature.Noon.AddSeconds(59), subjects: [new LogSubject(LogSubjectKind.Recording, recording.Wire)]),
            Line(2, LogLevel.Information, LogSource.Driver, at: LogsFeature.Noon.AddMinutes(1)),
            Line(3, LogLevel.Information, at: LogsFeature.Noon.AddMinutes(4), subjects: [new LogSubject(LogSubjectKind.Recording, recording.Wire)]),
            Line(4, LogLevel.Information, LogSource.Driver, at: LogsFeature.Noon.AddMinutes(5)),
            Line(5, LogLevel.Information, LogSource.Driver, at: LogsFeature.Noon.AddMinutes(10).AddSeconds(30)),
            Line(6, LogLevel.Information, at: LogsFeature.Noon.AddMinutes(30), subjects: [new LogSubject(LogSubjectKind.EncodeJob, job.Id.Wire)]),
            Line(7, LogLevel.Information, at: LogsFeature.Noon.AddMinutes(40), subjects: [new LogSubject(LogSubjectKind.Recording, RecordingId.New().Wire)]));

        (_, JsonElement body) = await feature.GetAsync($"/api/logs?recording={recording.Wire}");

        Assert.Equal([6L, 5L, 3L, 2L, 1L], Ids(body).Ids);
    }

    [Fact(DisplayName = "FR-004: a period of ISO 8601 moments chooses the lines written within it, either end left open")]
    public async Task APeriodChoosesTheLinesWrittenWithinIt()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold([.. Enumerable.Range(1, 6).Select(id => Line(id, LogLevel.Information))]);

        (_, JsonElement both) = await feature.GetAsync("/api/logs?from=2031-03-04T21:00:02%2B09:00&to=2031-03-04T12:00:04Z");
        (_, JsonElement since) = await feature.GetAsync("/api/logs?from=2031-03-04T12:00:05Z");

        Assert.Equal([4L, 3L, 2L], Ids(both).Ids);
        Assert.Equal([6L, 5L], Ids(since).Ids);
    }

    [Theory(DisplayName = "FR-004: a request outside what the list answers is refused in the envelope")]
    [InlineData("before=0")]
    [InlineData("after=-1")]
    [InlineData("limit=0")]
    [InlineData("source=99")]
    [InlineData("source=nobody")]
    [InlineData("level=critical")]
    [InlineData("level=9")]
    [InlineData("recording=nonsense")]
    [InlineData("recording=01234567-89ab-cdef-0123-456789abcdef")]
    [InlineData("from=yesterday")]
    [InlineData("from=2031-03-04T12:00:05Z&to=2031-03-04T12:00:04Z")]
    public async Task ARequestOutsideWhatTheListAnswersIsRefused(string query)
    {
        await using LogsFeature feature = new();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
    }

    private static (long[] Ids, bool More) Ids(JsonElement body)
    {
        JsonElement data = body.GetProperty("data");

        return ([.. data.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("id").GetInt64())], data.GetProperty("more").GetBoolean());
    }

    private static LogLine Line(
        long id,
        LogLevel level,
        LogSource source = LogSource.Api,
        string message = "A made-up line.",
        IReadOnlyList<LogSubject>? subjects = null,
        DateTime? at = null)
        => LogLine.Rehydrate(id, at ?? LogsFeature.Noon.AddSeconds(id), source, level, "Carina.Made.Up", message, null, subjects);
}

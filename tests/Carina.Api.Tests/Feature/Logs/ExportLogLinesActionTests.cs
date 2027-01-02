using System.IO.Compression;
using System.Net;
using System.Text.Json;

using Carina.Api.Common;
using Carina.Domain.Captions;
using Carina.Domain.DriverStatus;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Logs;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

using Puppis.Contracts;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class ExportLogLinesActionTests
{
    [Fact(DisplayName = "S-4: the lines chosen come oldest first, both services mixed by time, as a UTF-8 .log file named for the Japan time")]
    public async Task TheLinesChosenComeOldestFirst()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            Line(1, LogLevel.Warning, LogSource.Driver, "The made-up card did not answer.", "System.TimeoutException: made up", at: 3),
            Line(2, LogLevel.Information, LogSource.Api, "A made-up line.", at: 1),
            Line(3, LogLevel.Critical, LogSource.Api, "The made-up store fell over.", at: 2));

        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export?level=warning&level=error");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("carina-logs-20310304-210000.log", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal(
            "2031-03-04 21:00:02.000 CRITICAL API Carina.Made.Up The made-up store fell over.\n"
            + "2031-03-04 21:00:03.000 WARN driver Carina.Made.Up The made-up card did not answer.\n"
            + "    System.TimeoutException: made up\n",
            Body(await response.Content.ReadAsStringAsync()));
    }

    [Fact(DisplayName = "S-4: the file begins with when it was written, the period in Japan time, the choice, the count, both versions and whether it was redacted")]
    public async Task TheFileBeginsWithWhatItHolds()
    {
        await using LogsFeature feature = new();
        feature.Driver.Current = DriverObservation.Of(new DriverHello(DriverProtocol.Version, "boot-a", []) { Version = "9.8.7" }, []);
        feature.Lines.Hold(Line(1, LogLevel.Warning, LogSource.Driver, "A made-up line.", at: 1));

        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export?from=2031-03-04T11:00:00Z&level=warning&source=driver&q=made");

        Assert.Equal(
            [
                "# Carina log export",
                "# Exported at: 2031-03-04 21:00:00.000 +09:00",
                "# Period: 2031-03-04 20:00:00.000 +09:00 to 2031-03-04 21:00:00.000 +09:00",
                "# Service: driver",
                "# Levels: WARN",
                "# Text: made",
                "# Lines: 1",
                $"# Carina version: {ProcessRecord.Version}",
                "# Driver version: 9.8.7",
                "# Redacted: no",
            ],
            Heading(await response.Content.ReadAsStringAsync()));
    }

    [Fact(DisplayName = "S-4: a driver that does not say its version is written down as not saying it")]
    public async Task ADriverThatDoesNotSayItsVersionIsWrittenDown()
    {
        await using LogsFeature feature = new();

        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export");

        Assert.Contains("# Driver version: unknown, the driver did not say", Heading(await response.Content.ReadAsStringAsync()));
    }

    [Fact(DisplayName = "S-4: the export of a recording holds the driver's lines of its times and the lines after them that name it, and says which recording and which times")]
    public async Task TheExportOfARecordingHoldsTheDriversLines()
    {
        await using LogsFeature feature = new();
        RecordingId recording = RecordingId.New();
        feature.Recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", LogsFeature.Noon.AddMinutes(-30), LogsFeature.Noon.AddMinutes(-10));
        feature.Lines.Hold(
            Line(1, LogLevel.Information, LogSource.Driver, "Tuned in.", at: -1800),
            Line(2, LogLevel.Information, LogSource.Driver, "Later.", at: -500),
            LogLine.Rehydrate(3, LogsFeature.Noon.AddSeconds(-400), LogSource.Api, LogLevel.Information, "Carina.Made.Up", "Removed.", null, [new LogSubject(LogSubjectKind.Recording, recording.Wire)]));

        using HttpResponseMessage response = await GetAsync(feature, $"/api/logs/export?recording={recording.Wire}");
        string text = await response.Content.ReadAsStringAsync();

        Assert.Contains($"# Recording: {recording.Wire} Made-up Programme", Heading(text));
        Assert.Contains("#   lines written from 2031-03-04 20:29:00.000 +09:00 to 2031-03-04 20:51:00.000 +09:00", Heading(text));
        Assert.Equal(
            "2031-03-04 20:30:00.000 INFO driver Carina.Made.Up Tuned in.\n"
            + "2031-03-04 20:53:20.000 INFO API Carina.Made.Up Removed.\n",
            Body(text));
    }

    [Fact(DisplayName = "S-4: redacting replaces addresses, hosts, paths in the storage places and titles with marks, keeps the recording's id, and says it is not complete")]
    public async Task RedactingReplacesWithMarks()
    {
        await using LogsFeature feature = new(services => services.AddSingleton(new EncodeSettings { OutputRoots = [new StorageRootPath(new OutputRoot("shelf"), "/srv/made")] }));
        RecordingId recording = RecordingId.New();
        feature.Recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", LogsFeature.Noon.AddMinutes(-30), LogsFeature.Noon);
        feature.Lines.Hold(Line(
            1,
            LogLevel.Information,
            LogSource.Api,
            $"Made-up Programme of {recording.Wire} went to /srv/made/up.ts by /api/logs/export for 192.0.2.50 and 2001:db8::50 via https://hooks.example.org/x.",
            at: -60));

        using HttpResponseMessage response = await GetAsync(feature, $"/api/logs/export?recording={recording.Wire}&redact=true");
        string text = await response.Content.ReadAsStringAsync();

        Assert.Contains($"# Recording: {recording.Wire} <title-1>", Heading(text));
        Assert.Contains(Heading(text), line => line.StartsWith("# Redacted: yes.", StringComparison.Ordinal) && line.EndsWith("read the file through before you publish it.", StringComparison.Ordinal));
        Assert.Equal(
            $"2031-03-04 20:59:00.000 INFO API Carina.Made.Up <title-1> of {recording.Wire} went to <path-1>.ts by /api/logs/export for <ip-1> and <ip-2> via https://<host-1>/x.\n",
            Body(text));
    }

    [Fact(DisplayName = "S-4: the storage places hidden are those of the recordings, the encodes, the encoder's work, the thumbnails and the captions")]
    public async Task TheStoragePlacesHiddenAreThoseTheSettingsName()
    {
        await using LogsFeature feature = new(services =>
        {
            services.AddSingleton(new IntegritySettings { OutputRoots = [new StorageRootPath(new OutputRoot("primary"), "/srv/made-up/recorded")] });
            services.AddSingleton(new EncodeSettings { OutputRoots = [new StorageRootPath(new OutputRoot("shelf"), "/srv/made-up/encoded")], WorkedIn = "/srv/made-up/work" });
            services.AddSingleton(new ThumbnailSettings { WrittenTo = "/srv/made-up/thumbs" });
            services.AddSingleton(new CaptionSettings { WrittenTo = "/srv/made-up/captions" });
        });
        feature.Lines.Hold(Line(
            1,
            LogLevel.Information,
            LogSource.Api,
            "/srv/made-up/recorded/a.ts /srv/made-up/encoded/b.mp4 /srv/made-up/work/c.tmp /srv/made-up/thumbs/d.jpg /srv/made-up/captions/e.captions /srv/made-up/other/f.ts",
            at: 1));

        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export?redact=true");

        Assert.Equal(
            "2031-03-04 21:00:01.000 INFO API Carina.Made.Up <path-1>.ts <path-2>.mp4 <path-3>.tmp <path-4>.jpg <path-5>.captions /srv/made-up/other/f.ts\n",
            Body(await response.Content.ReadAsStringAsync()));
    }

    [Fact(DisplayName = "S-4: the recordings' places hidden are those mounted when the export is asked for")]
    public async Task TheRecordingsPlacesHiddenAreThoseMountedWhenTheExportIsAskedFor()
    {
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(new OutputRoot("primary"), "/srv/made-up/recorded"));
        await using LogsFeature feature = new(services => services.AddSingleton<IOutputRootMounts>(mounts));
        feature.Lines.Hold(Line(
            1,
            LogLevel.Information,
            LogSource.Api,
            "/srv/made-up/recorded/a.ts /srv/made-up/added/b.ts",
            at: 1));

        using HttpResponseMessage before = await GetAsync(feature, "/api/logs/export?redact=true");
        mounts.Hold(
            new StorageRootPath(new OutputRoot("primary"), "/srv/made-up/recorded"),
            new StorageRootPath(new OutputRoot("added"), "/srv/made-up/added"));
        using HttpResponseMessage after = await GetAsync(feature, "/api/logs/export?redact=true");

        Assert.Equal(
            "2031-03-04 21:00:01.000 INFO API Carina.Made.Up <path-1>.ts /srv/made-up/added/b.ts\n",
            Body(await before.Content.ReadAsStringAsync()));
        Assert.Equal(
            "2031-03-04 21:00:01.000 INFO API Carina.Made.Up <path-1>.ts <path-2>.ts\n",
            Body(await after.Content.ReadAsStringAsync()));
    }

    [Fact(DisplayName = "S-4: above the size for compressing, the file comes as .log.gz and holds the same text")]
    public async Task AboveTheSizeForCompressingTheFileComesGzipped()
    {
        await using LogsFeature feature = new();
        feature.Limits = new LogExportLimits(10, 1_000_000);
        feature.Lines.Hold(Line(1, LogLevel.Information, LogSource.Api, "A made-up line.", at: 1));

        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export");
        byte[] gzipped = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/gzip", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("carina-logs-20310304-210000.log.gz", response.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("2031-03-04 21:00:01.000 INFO API Carina.Made.Up A made-up line.\n", Body(Gunzipped(gzipped)));
    }

    [Fact(DisplayName = "S-4: a whole export ends with the count of lines written")]
    public async Task AWholeExportEndsWithTheCountWritten()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(Line(1, LogLevel.Information, LogSource.Api, "One.", at: 1), Line(2, LogLevel.Information, LogSource.Api, "Two.", at: 2));

        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export");

        Assert.EndsWith("Two.\n# End of export: 2 lines\n", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "S-4: when reading the lines fails part way, the receiver has a 200 whose body breaks off or ends without the end of export")]
    [InlineData("")]
    [InlineData("?q=made")]
    public async Task WhenReadingFailsPartWayTheBodyHasNoEnd(string query)
    {
        await using LogsFeature feature = new();
        feature.Limits = query.Length is 0 ? LogExportLimits.Default : new LogExportLimits(10, 1_000_000);
        feature.Lines.Hold(Line(1, LogLevel.Information, LogSource.Api, "Made one.", at: 1), Line(2, LogLevel.Information, LogSource.Api, "Made two.", at: 2));
        feature.Lines.ReadingFailsAfter = 1;

        using HttpResponseMessage response = await feature.Client.GetAsync(new Uri("/api/logs/export" + query, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead);
        using MemoryStream received = new();
        Exception? broken = await Record.ExceptionAsync(async () => await (await response.Content.ReadAsStreamAsync()).CopyToAsync(received));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(broken);
        Assert.DoesNotContain("# End of export", System.Text.Encoding.UTF8.GetString(received.ToArray()), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "FR-010: the size said for an export is the bytes of its lines as written, when every level and service is the widest")]
    public async Task TheSizeSaidIsTheBytesOfTheLinesWritten()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            LogLine.Rehydrate(1, LogsFeature.Noon, LogSource.Driver, LogLevel.Critical, "Made.Up", "First.\nSecond.", "System.Exception: x\n   at Made.Up()\n   at Made.Down()", null),
            LogLine.Rehydrate(2, LogsFeature.Noon.AddSeconds(1), LogSource.Driver, LogLevel.Critical, "Made.Up", "Écrit.", null, null));

        (_, JsonElement size) = await feature.GetAsync("/api/logs/export/size");
        using HttpResponseMessage response = await GetAsync(feature, "/api/logs/export");
        string text = await response.Content.ReadAsStringAsync();
        string lines = string.Concat(text.Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#')).Select(line => line + "\n"));

        Assert.Equal(size.GetProperty("data").GetProperty("bytes").GetInt64(), System.Text.Encoding.UTF8.GetByteCount(lines));
    }

    [Fact(DisplayName = "S-4: above the size for refusing, the export is refused as too large in the envelope")]
    public async Task AboveTheSizeForRefusingTheExportIsRefused()
    {
        await using LogsFeature feature = new();
        feature.Limits = new LogExportLimits(10, 20);
        feature.Lines.Hold(Line(1, LogLevel.Information, LogSource.Api, "A made-up line.", at: 1));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs/export");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
        Assert.False(body.GetProperty("status").GetBoolean());
        Assert.Contains("narrow the period", body.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "FR-008: an export asked for outside what it answers is refused in the envelope")]
    [InlineData("source=99")]
    [InlineData("level=critical")]
    [InlineData("recording=nonsense")]
    [InlineData("to=never")]
    [InlineData("from=2031-03-04T12:00:01Z&to=2031-03-04T12:00:00Z")]
    [InlineData("redact=perhaps")]
    public async Task AnExportOutsideWhatItAnswersIsRefused(string query)
    {
        await using LogsFeature feature = new();

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs/export?" + query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.False(body.GetProperty("status").GetBoolean());
    }

    private static async Task<HttpResponseMessage> GetAsync(LogsFeature feature, string path)
        => await feature.Client.GetAsync(new Uri(path, UriKind.Relative));

    private static string[] Heading(string text) => [.. text.Split('\n').TakeWhile(line => line.StartsWith('#'))];

    private static string Body(string text) => string.Concat(text.Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#')).Select(line => line + "\n"));

    private static string Gunzipped(byte[] gzipped)
    {
        using MemoryStream source = new(gzipped);
        using GZipStream unpacked = new(source, CompressionMode.Decompress);
        using StreamReader reader = new(unpacked, System.Text.Encoding.UTF8);

        return reader.ReadToEnd();
    }

    private static LogLine Line(long id, LogLevel level, LogSource source, string message, string? exception = null, int at = 0)
        => LogLine.Rehydrate(id, LogsFeature.Noon.AddSeconds(at), source, level, "Carina.Made.Up", message, exception, null);
}

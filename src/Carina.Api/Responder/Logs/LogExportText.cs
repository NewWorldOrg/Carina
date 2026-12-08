using System.Globalization;
using System.IO.Compression;
using System.Text;

using Carina.Domain.Base;
using Carina.Domain.Logs;

using LogLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Api.Responder.Logs;

public sealed record LogExportHeading(DateTimeOffset At, LogLineExport Export, string CarinaVersion, string? DriverVersion);

public static class LogExportText
{
    public const string MediaType = "text/plain; charset=utf-8";

    public const string CompressedMediaType = "application/gzip";

    public const string NotComplete = "The redaction is not complete: read the file through before you publish it.";

    private static readonly string Indent = new(' ', LogExportSize.Indent);

    private const string Stamp = "yyyy-MM-dd HH:mm:ss.fff";

    private const int WriterBuffer = 64 * 1024;

    private static readonly string[] Breaks = ["\r\n", "\r", "\n"];

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static string FileName(DateTimeOffset at, bool compressed)
        => $"carina-logs-{TimeZoneInfo.ConvertTime(at, JapanTimeZone.Instance).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}"
            + (compressed ? ".log.gz" : ".log");

    public static string MediaTypeOf(bool compressed) => compressed ? CompressedMediaType : MediaType;

    public static async Task WriteAsync(Stream body, LogExportHeading heading, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(heading);

        if (!heading.Export.Size.Compressed)
        {
            await WriteTextAsync(body, heading, cancellationToken);

            return;
        }

        await using GZipStream compressed = new(body, CompressionLevel.Optimal, leaveOpen: true);
        await WriteTextAsync(compressed, heading, cancellationToken);
    }

    public static string Heading(LogExportHeading heading)
    {
        ArgumentNullException.ThrowIfNull(heading);

        LogLineExport export = heading.Export;
        LogLineFilter filter = export.Filter;
        StringBuilder written = new();

        Said(written, "Carina log export");
        Said(written, $"Exported at: {Moment(heading.At)}");
        Said(written, $"Period: {(filter.From is { } from ? Moment(from) : "the oldest line kept")} to {Moment(filter.To ?? heading.At.UtcDateTime)}");
        Recording(written, export);
        Said(written, $"Service: {(filter.Source is { } source ? SourceOf(source) : "API and driver")}");
        Said(written, $"Levels: {(filter.Levels.Count is 0 ? "all" : string.Join(", ", filter.Levels.Distinct().Order().Select(ChoiceOf)))}");

        if (filter.Text is { } text)
        {
            Said(written, $"Text: {Redacted(text, export.Redaction)}");
        }

        Said(written, $"Lines: {export.Size.Lines.ToString(CultureInfo.InvariantCulture)}");
        Said(written, $"Carina version: {heading.CarinaVersion}");
        Said(written, $"Driver version: {heading.DriverVersion ?? "unknown, the driver did not say"}");
        Said(
            written,
            export.Redaction is null
                ? "Redacted: no"
                : "Redacted: yes. IP addresses, host names, paths and programme titles are replaced with marks such as <ip-1>, "
                    + $"the same value always with the same mark. {NotComplete}");

        return written.ToString();
    }

    public static string Line(LogLine line, LogRedaction? redaction)
    {
        ArgumentNullException.ThrowIfNull(line);

        StringBuilder written = new();
        string at = TimeZoneInfo.ConvertTimeFromUtc(line.WrittenAt, JapanTimeZone.Instance).ToString(Stamp, CultureInfo.InvariantCulture);
        string[] message = Lines(Redacted(line.Message, redaction));

        written.Append(CultureInfo.InvariantCulture, $"{at} {LevelOf(line.Level)} {SourceOf(line.Source)} {line.Category} {message[0]}\n");
        Indented(written, message.Skip(1));

        if (line.Exception is { } exception)
        {
            Indented(written, Lines(Redacted(exception, redaction)));
        }

        return written.ToString();
    }

    public static string LevelOf(LogLevel level)
        => level switch
        {
            LogLevel.Information => "INFO",
            LogLevel.Warning => "WARN",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "CRITICAL",
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "A line kept is information, a warning, an error or critical."),
        };

    public static string SourceOf(LogSource source)
        => source switch
        {
            LogSource.Api => "API",
            LogSource.Driver => "driver",
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, "A line comes from the API or the driver."),
        };

    private static async Task WriteTextAsync(Stream target, LogExportHeading heading, CancellationToken cancellationToken)
    {
        await using StreamWriter writer = new(target, Utf8, WriterBuffer, leaveOpen: true);
        LogRedaction? redaction = heading.Export.Redaction;

        long written = 0;

        await writer.WriteAsync(Heading(heading).AsMemory(), cancellationToken);

        await foreach (LogLine line in heading.Export.Lines.WithCancellation(cancellationToken))
        {
            await writer.WriteAsync(Line(line, redaction).AsMemory(), cancellationToken);
            written++;
        }

        await writer.WriteAsync($"# End of export: {written.ToString(CultureInfo.InvariantCulture)} lines\n".AsMemory(), cancellationToken);
        await writer.FlushAsync(cancellationToken);
    }

    private static void Recording(StringBuilder written, LogLineExport export)
    {
        if (export.Filter.Recording is not { } recording)
        {
            return;
        }

        string name = export.Recording is { } times ? $" {Redacted(times.Name, export.Redaction)}" : string.Empty;
        Said(written, $"Recording: {recording.Wire}{name}");

        foreach (LogWindow window in export.Windows)
        {
            Said(written, $"  lines written from {Moment(window.From)} to {Moment(window.To)}");
        }
    }

    private static string ChoiceOf(LogLevelChoice choice)
        => choice switch
        {
            LogLevelChoice.Information => "INFO",
            LogLevelChoice.Warning => "WARN",
            LogLevelChoice.Error => "ERROR and CRITICAL",
            _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "A level is chosen as information, a warning or an error."),
        };

    private static string Moment(DateTime at) => Moment(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)));

    private static string Moment(DateTimeOffset at)
        => TimeZoneInfo.ConvertTime(at, JapanTimeZone.Instance).ToString($"{Stamp} zzz", CultureInfo.InvariantCulture);

    private static string Redacted(string text, LogRedaction? redaction) => redaction?.Redact(text) ?? text;

    private static void Said(StringBuilder written, string line) => written.Append("# ").Append(line).Append('\n');

    private static void Indented(StringBuilder written, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            written.Append(Indent).Append(line).Append('\n');
        }
    }

    private static string[] Lines(string text) => text.Split(Breaks, StringSplitOptions.None);
}

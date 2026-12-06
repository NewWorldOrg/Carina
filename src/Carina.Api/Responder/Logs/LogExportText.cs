using System.Globalization;
using System.Text;

using Carina.Domain.Base;
using Carina.Domain.Logs;

using LogLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Api.Responder.Logs;

public static class LogExportText
{
    public const string MediaType = "text/plain; charset=utf-8";

    private const string Indent = "    ";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static string FileName(DateTimeOffset at)
        => $"logs-{TimeZoneInfo.ConvertTime(at, JapanTimeZone.Instance).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt";

    public static byte[] Bytes(LogLineExport export) => Utf8.GetBytes(Text(export));

    public static string Text(LogLineExport export)
    {
        ArgumentNullException.ThrowIfNull(export);

        StringBuilder written = new();

        foreach (LogLine line in export.Lines)
        {
            Write(written, line);
        }

        if (export.Omitted > 0)
        {
            written.Append(CultureInfo.InvariantCulture, $"{export.Omitted} older lines were left out.\n");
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

    private static void Write(StringBuilder written, LogLine line)
    {
        string at = TimeZoneInfo.ConvertTimeFromUtc(line.WrittenAt, JapanTimeZone.Instance)
            .ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        string[] message = Lines(line.Message);

        written.Append(CultureInfo.InvariantCulture, $"{at} {LevelOf(line.Level)} {SourceOf(line.Source)} {line.Category} {message[0]}\n");
        Indented(written, message.Skip(1));

        if (line.Exception is { } exception)
        {
            Indented(written, Lines(exception));
        }
    }

    private static void Indented(StringBuilder written, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            written.Append(Indent).Append(line).Append('\n');
        }
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');
}

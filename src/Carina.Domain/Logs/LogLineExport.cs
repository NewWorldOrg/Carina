namespace Carina.Domain.Logs;

public sealed record LogLineExport(
    LogExportSize Size,
    LogLineFilter Filter,
    LogRecordingTimes? Recording,
    IReadOnlyList<LogWindow> Windows,
    LogRedaction? Redaction,
    IAsyncEnumerable<LogLine> Lines);

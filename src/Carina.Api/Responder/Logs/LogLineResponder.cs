using Carina.Domain.Logs;

using LogLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Api.Responder.Logs;

public sealed record LogSubjectResponder(LogSubjectKind Kind, string Id, string? Label, string? RecordingId)
{
    public static LogSubjectResponder Of(LabelledLogSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        return new LogSubjectResponder(subject.Kind, subject.Id, subject.Label, subject.RecordingId);
    }
}

public sealed record LogLineResponder(
    long Id,
    DateTime At,
    LogSource Source,
    LogLevel Level,
    string Category,
    string Message,
    string? Exception,
    IReadOnlyList<LogSubjectResponder> Subjects)
{
    public static LogLineResponder Of(LabelledLogLine labelled)
    {
        ArgumentNullException.ThrowIfNull(labelled);

        LogLine line = labelled.Line;

        return new LogLineResponder(
            line.Id,
            line.WrittenAt,
            line.Source,
            line.Level,
            line.Category,
            line.Message,
            line.Exception,
            [.. labelled.Subjects.Select(LogSubjectResponder.Of)]);
    }
}

public sealed record LogLineListResponder(IReadOnlyList<LogLineResponder> Lines, bool More)
{
    public static LogLineListResponder Of(LogLinePage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        return new LogLineListResponder([.. page.Lines.Select(LogLineResponder.Of)], page.More);
    }
}

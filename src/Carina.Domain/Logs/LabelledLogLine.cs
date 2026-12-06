namespace Carina.Domain.Logs;

public sealed record LabelledLogLine(LogLine Line, IReadOnlyList<LabelledLogSubject> Subjects);

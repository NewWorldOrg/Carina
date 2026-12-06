namespace Carina.Domain.Logs;

public sealed record LabelledLogSubject(LogSubjectKind Kind, string Id, string? Label, string? RecordingId);

namespace Carina.Domain.Logs;

public sealed record LogRecordingTimes(string Name, DateTime StartedAt, DateTime? StoppedAt);

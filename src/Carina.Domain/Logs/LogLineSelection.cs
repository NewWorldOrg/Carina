namespace Carina.Domain.Logs;

public sealed record LogLineSelection
{
    public static LogLineSelection Everything { get; } = new();

    public LogSource? Source { get; init; }

    public IReadOnlyList<LogLevel> Levels { get; init; } = [];

    public string? Text { get; init; }

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    public IReadOnlyList<LogWindow>? Within { get; init; }

    public IReadOnlyList<LogSubject>? Naming { get; init; }

    public long? UpTo { get; init; }
}

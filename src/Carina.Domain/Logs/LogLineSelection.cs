namespace Carina.Domain.Logs;

public sealed record LogLineSelection
{
    public static LogLineSelection Everything { get; } = new();

    public LogSource? Source { get; init; }

    public IReadOnlyList<LogLevel> Levels { get; init; } = [];

    public string? Text { get; init; }

    public IReadOnlyList<LogSubject>? NamingAny { get; init; }
}

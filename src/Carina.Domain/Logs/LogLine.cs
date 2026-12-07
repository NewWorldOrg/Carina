using Carina.Domain.Base;

namespace Carina.Domain.Logs;

public sealed class LogLine
{
    private const char NotStorable = '\0';

    private const char Replaced = '\ufffd';

    private LogLine()
    {
    }

    public long Id { get; private set; }

    public DateTime WrittenAt { get; private set; }

    public LogSource Source { get; private set; }

    public LogLevel Level { get; private set; }

    public string Category { get; private set; } = string.Empty;

    public string Message { get; private set; } = string.Empty;

    public string? Exception { get; private set; }

    public IReadOnlyList<LogSubject>? Subjects { get; private set; }

    public static LogLine Rehydrate(
        long id,
        DateTime writtenAt,
        LogSource source,
        LogLevel level,
        string category,
        string message,
        string? exception,
        IReadOnlyList<LogSubject>? subjects)
    {
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(message);

        return new LogLine
        {
            Id = id,
            WrittenAt = UtcTimes.Required(writtenAt, nameof(writtenAt)),
            Source = Enum.IsDefined(source) ? source : throw new ArgumentOutOfRangeException(nameof(source), source, "A line comes from the API or the driver."),
            Level = Enum.IsDefined(level) ? level : throw new ArgumentOutOfRangeException(nameof(level), level, "A line kept is information, a warning, an error or critical."),
            Category = category,
            Message = message,
            Exception = exception,
            Subjects = subjects is { Count: > 0 } named ? [.. named] : null,
        };
    }

    public static LogLine Write(
        DateTime writtenAt,
        LogSource source,
        LogLevel level,
        string category,
        string message,
        string? exception,
        IReadOnlyList<LogSubject> subjects)
    {
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(subjects);

        return Rehydrate(
            0,
            writtenAt,
            source,
            level,
            Storable(category),
            Storable(message),
            exception is null ? null : Storable(exception),
            [.. subjects.Select(subject => new LogSubject(subject.Kind, Storable(subject.Id)))]);
    }

    private static string Storable(string said) => said.Replace(NotStorable, Replaced);
}

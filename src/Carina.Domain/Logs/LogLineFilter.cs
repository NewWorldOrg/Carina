using Carina.Domain.Base;
using Carina.Domain.Recordings;

namespace Carina.Domain.Logs;

public sealed record LogLineFilter
{
    public LogSource? Source { get; init; }

    public IReadOnlyList<LogLevelChoice> Levels { get; init; } = [];

    public string? Text { get; init; }

    public RecordingId? Recording { get; init; }

    public static LogLineFilter? For(
        LogSource? source,
        IReadOnlyList<LogLevelChoice>? levels,
        string? text,
        RecordingId? recording)
    {
        if (source is { } named && !Enum.IsDefined(named))
        {
            return null;
        }

        return ListingGuards.NamedIn(levels) is { } chosen
            ? new LogLineFilter
            {
                Source = source,
                Levels = chosen,
                Text = string.IsNullOrEmpty(text) ? null : text,
                Recording = recording,
            }
            : null;
    }

    public IReadOnlyList<LogLevel> LevelsKept()
        => [.. Levels.Distinct().SelectMany(Kept).Order()];

    private static IEnumerable<LogLevel> Kept(LogLevelChoice choice)
        => choice switch
        {
            LogLevelChoice.Information => [LogLevel.Information],
            LogLevelChoice.Warning => [LogLevel.Warning],
            LogLevelChoice.Error => [LogLevel.Error, LogLevel.Critical],
            _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, "A level is chosen as information, a warning or an error."),
        };
}

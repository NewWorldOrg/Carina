using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Fixtures;

internal sealed record WrittenLine(
    string Category,
    LogLevel Level,
    string Text,
    IReadOnlyList<KeyValuePair<string, object?>> Values,
    Exception? Thrown)
{
    public object? Value(string name) => Values.FirstOrDefault(value => value.Key == name).Value;

    public string Only(string name) => Value(name)?.ToString() ?? string.Empty;
}

internal sealed class WrittenLines : ILoggerProvider
{
    private readonly List<WrittenLine> written = [];

    public IReadOnlyList<WrittenLine> Everything
    {
        get
        {
            lock (written)
            {
                return [.. written];
            }
        }
    }

    public IReadOnlyList<WrittenLine> Kept => At(LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical);

    public IReadOnlyList<WrittenLine> At(params LogLevel[] levels)
        => [.. Everything.Where(line => levels.Contains(line.Level))];

    public IReadOnlyList<WrittenLine> Starting(string text)
        => [.. Everything.Where(line => line.Text.StartsWith(text, StringComparison.Ordinal))];

    public IReadOnlyList<WrittenLine> Saying(string text)
        => [.. Everything.Where(line => line.Text.Contains(text, StringComparison.Ordinal))];

    public ILogger<T> For<T>() => new Logger<T>(new LoggerFactory([this]));

    public ILogger CreateLogger(string categoryName) => new Line(written, categoryName);

    public void Dispose()
    {
    }

    private sealed class Line(List<WrittenLine> written, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            var line = new WrittenLine(
                category,
                logLevel,
                formatter(state, exception),
                state as IReadOnlyList<KeyValuePair<string, object?>> ?? [],
                exception);

            lock (written)
            {
                written.Add(line);
            }
        }
    }
}

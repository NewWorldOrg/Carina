using Carina.Domain.Logs;
using Carina.Infrastructure.Auth;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using LineLevel = Carina.Domain.Logs.LogLevel;
using SaidLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Logs;

public sealed class LogLineLoggerProvider(LogLineBuffer buffer, TimeProvider clock) : ILoggerProvider
{
    public static IReadOnlyList<string> CategoriesNotKept { get; } =
    [
        typeof(LogLineWriterJob).FullName!,
    ];

    public static IReadOnlyList<(string Category, EventId Said)> LinesNotKept { get; } =
    [
        (typeof(LocalAccountBootstrap).FullName!, LocalAccountBootstrap.TheFirstPassword),
    ];

    public static LineLevel? Kept(SaidLevel level)
        => level switch
        {
            SaidLevel.Information => LineLevel.Information,
            SaidLevel.Warning => LineLevel.Warning,
            SaidLevel.Error => LineLevel.Error,
            SaidLevel.Critical => LineLevel.Critical,
            _ => null,
        };

    public ILogger CreateLogger(string categoryName)
        => CategoriesNotKept.Contains(categoryName, StringComparer.Ordinal)
            ? NullLogger.Instance
            : new LineKeeper(categoryName, buffer, clock);

    public void Dispose()
    {
    }

    private sealed class LineKeeper(string category, LogLineBuffer buffer, TimeProvider clock) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(SaidLevel logLevel) => Kept(logLevel) is not null && !LogLineWriting.IsUnderway;

        public void Log<TState>(
            SaidLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            if (Kept(logLevel) is not { } level || LogLineWriting.IsUnderway || LinesNotKept.Contains((category, eventId)))
            {
                return;
            }

            buffer.Hold(LogLine.Write(
                clock.GetUtcNow().UtcDateTime,
                LogSource.Api,
                level,
                category,
                formatter(state, exception),
                exception?.ToString(),
                LogSubjectNames.In(state)));
        }
    }
}

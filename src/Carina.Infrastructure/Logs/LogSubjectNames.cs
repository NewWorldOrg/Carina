using System.Globalization;

using Carina.Domain.Logs;

namespace Carina.Infrastructure.Logs;

public static class LogSubjectNames
{
    public static IReadOnlyDictionary<string, LogSubjectKind> Kinds { get; } =
        new Dictionary<string, LogSubjectKind>(StringComparer.Ordinal)
        {
            ["Recording"] = LogSubjectKind.Recording,
            ["Job"] = LogSubjectKind.EncodeJob,
            ["Reservation"] = LogSubjectKind.Reservation,
        };

    public static IReadOnlyList<LogSubject> In<TState>(TState state)
    {
        if (state is not IReadOnlyList<KeyValuePair<string, object?>> values)
        {
            return [];
        }

        List<LogSubject> named = [];

        foreach (KeyValuePair<string, object?> value in values)
        {
            if (Subject(value) is { } subject && !named.Contains(subject))
            {
                named.Add(subject);
            }
        }

        return named;
    }

    private static LogSubject? Subject(KeyValuePair<string, object?> value)
        => Kinds.TryGetValue(value.Key, out LogSubjectKind kind) && Text(value.Value) is { } id
            ? new LogSubject(kind, id)
            : null;

    private static string? Text(object? value)
        => Convert.ToString(value, CultureInfo.InvariantCulture) is { } text && !string.IsNullOrWhiteSpace(text) ? Ledgered(text) : null;

    private static string Ledgered(string text)
        => Guid.TryParse(text, out Guid id) ? id.ToString("N", CultureInfo.InvariantCulture) : text;
}

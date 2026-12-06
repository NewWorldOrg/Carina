using System.Text.Json;
using System.Text.Json.Serialization;

using Carina.Domain.Logs;

namespace Carina.Infrastructure.Persistence.Configurations;

public static class LogVocabulary
{
    public const int NameLength = 16;

    private static readonly JsonSerializerOptions SubjectOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static string Of<T>()
        where T : struct, Enum
        => string.Join(", ", Enum.GetNames<T>().Select(name => $"'{name}'"));

    public static string Written(IReadOnlyList<LogSubject> subjects) => JsonSerializer.Serialize(subjects, SubjectOptions);

    public static IReadOnlyList<LogSubject> Read(string stored)
        => JsonSerializer.Deserialize<List<LogSubject>>(stored, SubjectOptions) ?? [];
}

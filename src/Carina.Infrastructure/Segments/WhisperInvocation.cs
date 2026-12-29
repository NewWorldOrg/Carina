using System.Globalization;

namespace Carina.Infrastructure.Segments;

public static class WhisperInvocation
{
    public const string Extension = ".json";

    public const string Way = "2";

    private const string ShortWindow = "1200";

    private static readonly TimeSpan LongestInTheShortWindow = TimeSpan.FromSeconds(21);

    public static IReadOnlyList<string> Arguments(string model, string sound, string written, int threads, TimeSpan length)
    {
        ArgumentException.ThrowIfNullOrEmpty(model);
        ArgumentException.ThrowIfNullOrEmpty(sound);
        ArgumentException.ThrowIfNullOrEmpty(written);
        ArgumentOutOfRangeException.ThrowIfLessThan(threads, 1);

        return
        [
            "-m",
            model,
            "-f",
            sound,
            "-l",
            "ja",
            "-t",
            threads.ToString(CultureInfo.InvariantCulture),
            "-bs",
            "5",
            "-bo",
            "5",
            .. Window(length),
            "-np",
            "-oj",
            "-of",
            written,
        ];
    }

    private static string[] Window(TimeSpan length) => length <= LongestInTheShortWindow ? ["-ac", ShortWindow] : [];
}

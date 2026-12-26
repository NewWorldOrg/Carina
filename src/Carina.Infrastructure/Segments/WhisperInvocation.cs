using System.Globalization;

namespace Carina.Infrastructure.Segments;

public static class WhisperInvocation
{
    public const string Extension = ".json";

    public static IReadOnlyList<string> Arguments(string model, string sound, string written, int threads)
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
            "-nf",
            "-bs",
            "1",
            "-bo",
            "1",
            "-np",
            "-oj",
            "-of",
            written,
        ];
    }
}

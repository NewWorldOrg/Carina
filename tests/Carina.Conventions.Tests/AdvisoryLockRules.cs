using System.Text.RegularExpressions;

namespace Carina.Conventions.Tests;

public static partial class AdvisoryLockRules
{
    public const string Migrations = "Migrations";

    public static IReadOnlyList<string> NumbersTakenTwice(string directory)
        => Numbers(directory)
            .GroupBy(taken => taken.Number, taken => taken.Taker)
            .Where(takers => takers.Count() > 1)
            .Select(takers => $"{takers.Key}: {string.Join(", ", takers.Order(StringComparer.Ordinal))}")
            .Order(StringComparer.Ordinal)
            .ToArray();

    public static IReadOnlyList<(string Number, string Taker)> Numbers(string directory)
    {
        ILookup<bool, (string Number, string Taker)> written = Directory
            .EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(directory, file).Replace('\\', '/'), File: file))
            .Where(file => !file.Path.Split('/').Any(segment => segment is "obj" or "bin"))
            .SelectMany(file => Number()
                .Matches(File.ReadAllText(file.File))
                .Select(match => (match.Value.Replace("_", string.Empty, StringComparison.Ordinal), Taker(file.Path))))
            .ToLookup(taken => taken.Item2 == Migrations);

        return [.. written[false], .. written[true].Distinct()];
    }

    private static string Taker(string path) => path.Split('/').Contains(Migrations, StringComparer.Ordinal) ? Migrations : path;

    [GeneratedRegex(@"\b5_?243_?197_?610_?\d{3}(?!_?\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}

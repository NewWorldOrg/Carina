using System.Text;

namespace Carina.Domain.Segments;

public sealed class CommonLetterPairs
{
    public const int NamesInTenThousand = 75;

    public const int OfAFewNames = 2;

    public static readonly CommonLetterPairs None = new([]);

    private readonly HashSet<(Rune, Rune)> pairs;

    private CommonLetterPairs(HashSet<(Rune, Rune)> pairs) => this.pairs = pairs;

    public static CommonLetterPairs Of(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        string[] told = [.. names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal)];
        int most = Math.Max(told.Length * NamesInTenThousand / 10_000, OfAFewNames);

        return new CommonLetterPairs([.. told.SelectMany(ProgrammeNames.PairsIn).CountBy(pair => pair).Where(counted => counted.Value > most).Select(counted => counted.Key)]);
    }

    public bool Has((Rune, Rune) pair) => pairs.Contains(pair);
}

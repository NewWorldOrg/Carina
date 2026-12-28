using System.Text;
using System.Text.RegularExpressions;

using Carina.Domain.Programmes;

namespace Carina.Domain.Segments;

public sealed partial class ProgrammeNames
{
    public const int LongEnough = 3;

    public const int EnoughWords = 2;

    public static readonly IReadOnlyList<string> NextEpisode = ["次回の", "次回は", "次回も", "また次回", "また来週", "お楽しみに", "お話をお送り"];

    public static readonly IReadOnlyList<string> Selling = ["発売", "円", "ブルーレイ", "dvd", "公開", "劇場", "検索", "cm", "配信中"];

    private readonly HashSet<(Rune, Rune)> own;

    private readonly HashSet<(Rune, Rune)> onlyOwn;

    private readonly HashSet<(Rune, Rune)> onlyNext;

    private ProgrammeNames(HashSet<(Rune, Rune)> own, HashSet<(Rune, Rune)> next, CommonLetterPairs common)
    {
        this.own = own;
        onlyOwn = [.. own.Except(next)];
        onlyNext = [.. next.Except(own).Where(pair => !common.Has(pair))];
    }

    public static ProgrammeNames Of(string own, string? next, CommonLetterPairs? common = null)
    {
        ArgumentNullException.ThrowIfNull(own);

        return new ProgrammeNames(PairsIn(own), PairsIn(next ?? string.Empty), common ?? CommonLetterPairs.None);
    }

    public static string Told(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        string unmarked = ProgrammeMarks.Symbols.Aggregate(text, (left, symbol) => left.Replace(symbol.Symbol, string.Empty, StringComparison.Ordinal));
        string folded = MarkInBrackets().Replace(ProgrammeSearchText.Folded(unmarked), string.Empty);

        return string.Concat(folded.EnumerateRunes().Where(letter => Rune.IsLetter(letter) || Rune.IsNumber(letter)));
    }

    public static HashSet<(Rune, Rune)> PairsIn(string name) => [.. PairsOf([.. Told(name).EnumerateRunes()]).Where(pair => !IsPlain(pair.Item1) || !IsPlain(pair.Item2))];

    public bool AnnounceTheNextEpisode(string heard)
    {
        string told = Told(heard);

        return Has(told, NextEpisode) && !Has(told, Selling) && Longest(WordsOf(told, own)) >= LongEnough;
    }

    public bool NameTheNextProgramme(string heard)
    {
        string told = Told(heard);
        string[] next = WordsOf(told, onlyNext);

        return (Longest(next) >= LongEnough || next.Length >= EnoughWords)
            && Longest(WordsOf(told, onlyOwn)) < LongEnough
            && !Has(told, NextEpisode);
    }

    private static bool Has(string told, IReadOnlyList<string> sayings) => sayings.Any(saying => told.Contains(saying, StringComparison.Ordinal));

    private static int Longest(string[] words) => words.Select(word => word.EnumerateRunes().Count()).DefaultIfEmpty().Max();

    private static IEnumerable<(Rune, Rune)> PairsOf(Rune[] letters) => letters.Zip(letters.Skip(1));

    private static string[] WordsOf(string told, HashSet<(Rune, Rune)> name)
    {
        Rune[] letters = [.. told.EnumerateRunes()];

        return
        [
            .. BoundaryCandidates.Runs([.. PairsOf(letters).Select(name.Contains)])
                .Select(run => string.Concat(letters[run.From..(run.To + 1)]))
                .Distinct(StringComparer.Ordinal),
        ];
    }

    private static bool IsPlain(Rune letter) => letter.Value is (>= 'ぁ' and <= 'ゟ') or (>= '0' and <= '9') or (>= 'a' and <= 'z');

    [GeneratedRegex(@"\[[^\[\]]{1,2}\]", RegexOptions.CultureInvariant)]
    private static partial Regex MarkInBrackets();
}

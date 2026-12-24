using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Carina.Domain.Programmes;

namespace Carina.Domain.Segments;

public sealed record NumberedEpisode(string Title, int Number);

public static partial class SeriesNames
{
    public const int ShortestSharedHead = 4;

    public const int ShortestSharedRun = 5;

    private const char FullWidthSpace = '　';

    private const char Cut = '';

    private const char Removed = '\t';

    private static readonly string[] MarkSymbols = [.. ProgrammeMarks.Symbols.Select(symbol => symbol.Symbol)];

    private static readonly string[] BracketedMarks = [.. MarkSymbols.Select(symbol => $"[{symbol.Normalize(NormalizationForm.FormKC)}]").Distinct()];

    private static readonly string[] WordsForAnAnime = ["アニメ", "アニメーション"];

    private static readonly char[] Ends = [' ', '\t', Cut];

    public static string? Of(string programmeName)
    {
        ArgumentNullException.ThrowIfNull(programmeName);

        string folded = Folded(programmeName);
        string series = TitleBeforeAnEpisode(folded) ?? WithoutSubtitles(Spaced(Head(Episode().Replace(folded, string.Empty))));

        return series.Length is 0 ? null : series;
    }

    public static string? ProgrammeNameOf(string programmeName)
    {
        ArgumentNullException.ThrowIfNull(programmeName);

        string name = Spaced(Folded(programmeName));

        return name.Length is 0 ? null : name;
    }

    public static int? EpisodeOf(string programmeName)
    {
        ArgumentNullException.ThrowIfNull(programmeName);

        return FirstNumbered(Folded(programmeName))?.Number;
    }

    public static NumberedEpisode? NumberedEpisodeOf(string programmeName)
    {
        ArgumentNullException.ThrowIfNull(programmeName);

        return FirstNumbered(Folded(programmeName)) is { } episode && HoldsATitle(episode.Title) ? episode : null;
    }

    public static bool Same(string? one, string? other) => one is not null && string.Equals(one, other, StringComparison.Ordinal);

    public static bool Link(string? one, string? other)
    {
        if (one is null || other is null)
        {
            return false;
        }

        (string shorter, string longer) = one.Length <= other.Length ? (one, other) : (other, one);

        return string.Equals(shorter, longer, StringComparison.Ordinal)
               || (shorter.Length >= ShortestSharedHead && longer.StartsWith(shorter, StringComparison.Ordinal));
    }

    public static bool MayBeOneWork(string? one, string? other)
    {
        if (one is null || other is null)
        {
            return false;
        }

        (string ones, string others) = (WithoutCommonParts(one), WithoutCommonParts(other));

        return Link(Spaced(ones), Spaced(others)) || BeginInTheSameWords(Spaced(ones), Spaced(others)) || Runs(ones).Overlaps(Runs(others));
    }

    private static string WithoutCommonParts(string name) => CommonParts().Replace(name, $"{Removed}").Trim(Ends);

    private static bool HoldsATitle(string words) => WithoutCommonParts(words).EnumerateRunes().Any(Rune.IsLetterOrDigit);

    private static string Spaced(string name) => string.Join(' ', name.Split(Ends, StringSplitOptions.RemoveEmptyEntries));

    private static bool BeginInTheSameWords(string one, string other)
        => $"{one} ".StartsWith($"{other} ", StringComparison.Ordinal) || $"{other} ".StartsWith($"{one} ", StringComparison.Ordinal);

    private static HashSet<string> Runs(string name)
        => [.. name.Replace(" ", string.Empty, StringComparison.Ordinal).Split(Removed).SelectMany(RunsOf)];

    private static IEnumerable<string> RunsOf(string part)
        => Enumerable.Range(0, Math.Max(0, part.Length - ShortestSharedRun + 1)).Select(at => part.Substring(at, ShortestSharedRun));

    private static string Folded(string name)
    {
        string unmarked = MarkSymbols.Aggregate(name.Replace(FullWidthSpace, Cut), (text, symbol) => text.Replace(symbol, string.Empty, StringComparison.Ordinal));
        string folded = unmarked.Normalize(NormalizationForm.FormKC);

        return BracketedMarks.Aggregate(folded, (text, mark) => text.Replace(mark, string.Empty, StringComparison.Ordinal));
    }

    private static string? TitleBeforeAnEpisode(string folded)
    {
        string before = folded[..Episode().Match(folded).Index];
        string title = Spaced(Head(SignsAtTheEnd().Replace(TopicAtTheEnd().Replace(before, string.Empty), string.Empty)));

        return HoldsATitle(title) && EveryBracketCloses(title) ? title : null;
    }

    private static bool EveryBracketCloses(string words) => words.Count(letter => letter is '「' or '『') == words.Count(letter => letter is '」' or '』');

    private static string Head(string folded)
    {
        string[] parts = folded.Split(Cut, 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return parts switch
        {
            [] => string.Empty,
            [string words, string title, ..] when SaysItIsAnAnime(words) => $"{words} {title}",
            _ => parts[0],
        };
    }

    private static bool SaysItIsAnAnime(string words) => WordsForAnAnime.Any(word => words.EndsWith(word, StringComparison.Ordinal));

    private static string WithoutSubtitles(string name)
    {
        Match subtitle = Subtitle().Match(name);

        if (!subtitle.Success)
        {
            return name;
        }

        string before = name[..subtitle.Index].Trim(Ends);

        return before.Length < ShortestSharedHead || (SaysItIsAnAnime(before) && subtitle.Value[0] is not '▽') ? name : WithoutSubtitles(before);
    }

    private static NumberedEpisode? FirstNumbered(string folded)
        => Episode().Matches(folded)
            .Select(match => Counted(match) is int number ? new NumberedEpisode(Spaced(folded[..match.Index]), number) : null)
            .FirstOrDefault(episode => episode is not null);

    private static int? Counted(Match match)
    {
        if (match.Groups["kanji"].Success)
        {
            return Kanji(match.Groups["kanji"].Value);
        }

        return int.TryParse(match.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int episode) ? episode : null;
    }

    private static int Kanji(string number)
    {
        int ten = number.IndexOf('十', StringComparison.Ordinal);

        if (ten < 0)
        {
            return Digit(number[0]);
        }

        int tens = ten is 0 ? 1 : Digit(number[0]);
        int ones = ten == number.Length - 1 ? 0 : Digit(number[^1]);

        return (tens * 10) + ones;
    }

    private static int Digit(char kanji) => "一二三四五六七八九".IndexOf(kanji, StringComparison.Ordinal) + 1;

    [GeneratedRegex(
        @"(?:第(?<number>[0-9]+)(?:話|回(?=\z|[ \t「」『』【〔(▽\uE000]))|第(?<kanji>[一二三四五六七八九]?十[一二三四五六七八九]?|[一二三四五六七八九])話|#(?<number>[0-9]+)|(?<number>[0-9]+)話(?!連続|一挙)|\((?<number>[0-9]{1,3})\)(?=[ \t]*(?:\z|[「」『』▽\uE000]|第[0-9]+週)))[ \t]*(?:「[^」]*」|『[^』]*』)?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Episode();

    [GeneratedRegex(
        @"[「」『』]"
        + @"|(?:TV|テレビ|ミニ|ショート)?アニメ(?:ーション|化)?"
        + @"|(?:(?:[0-9]+(?:st|nd|rd|th)|first|second|third|fourth|final)[ \t]*)?season[ \t]*[0-9]*"
        + @"|(?:第[ \t]*)?(?:[0-9]+|[一二三四五六七八九十]+)[ \t]*(?:期|クール|シーズン|シリーズ|周年)"
        + @"|シーズン[ \t]*[0-9]*|(?:TV|テレビ)?シリーズ"
        + @"|放送(?:開始|直前)?|再放送|一挙放送|公開|記念|[0-9]+月スタート"
        + @"|新番組|最終回|特別番組|特別編|特番|総集編|傑作選|スペシャル|セレクション|クリスマス"
        + @"|劇場版|映画|ロードショー|(?:HD|デジタル)?リマスター版?",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CommonParts();

    [GeneratedRegex(@"(?<=.{4})▽.*\z", RegexOptions.CultureInvariant)]
    private static partial Regex TopicAtTheEnd();

    [GeneratedRegex(@"[ \t\uE000★☆◆◇▼▽]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SignsAtTheEnd();

    [GeneratedRegex(@"(?:「[^「」]*」|『[^『』]*』|▽.*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Subtitle();
}

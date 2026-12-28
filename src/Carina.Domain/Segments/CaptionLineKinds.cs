using System.Text.RegularExpressions;

namespace Carina.Domain.Segments;

public static partial class CaptionLineKinds
{
    public static CaptionLineKind Of(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return CaptionLineKind.Nothing;
        }

        string said = string.Concat(text.Where(sign => !char.IsWhiteSpace(sign) && sign is not ('⚞' or '⚟' or '➡')));

        if (SongMarksAlone().IsMatch(said))
        {
            return CaptionLineKind.SongMark;
        }

        if (SongMarksAndLyrics().IsMatch(said))
        {
            return CaptionLineKind.Lyrics;
        }

        return said.AsSpan().ContainsAny('♪', '♬') ? CaptionLineKind.SongMarkAndWords : CaptionLineKind.Words;
    }

    [GeneratedRegex(@"\A(?:[♪♬][〜～]?)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SongMarksAlone();

    [GeneratedRegex(@"\A(?:[♪♬][〜～]?(?:「[^「」]*」|『[^『』]*』)?)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SongMarksAndLyrics();
}

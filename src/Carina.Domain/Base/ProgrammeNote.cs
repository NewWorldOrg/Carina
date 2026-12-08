using System.Text;

namespace Carina.Domain.Base;

public static class ProgrammeNote
{
    public const string InsteadOfAPath = "…";

    public const string InsteadOfACut = "…";

    public const int Longest = 1000;

    public static string Of(string said, int longest)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentOutOfRangeException.ThrowIfLessThan(longest, 1);

        string kept = WithoutPaths(said).Trim();

        return kept.Length <= longest ? kept : kept[^longest..];
    }

    public static string EndingFromAWord(string said, int longest)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(longest, 2);

        string kept = Of(said, int.MaxValue);

        if (kept.Length <= longest)
        {
            return kept;
        }

        string tail = kept[^(longest - 1)..];
        int space = char.IsWhiteSpace(kept[^longest]) ? -1 : tail.IndexOfAny([' ', '\n', '\t']);

        return $"{InsteadOfACut}{tail[(space + 1)..].TrimStart()}";
    }

    private static string WithoutPaths(string said)
    {
        var kept = new StringBuilder(said.Length);
        int at = 0;

        while (at < said.Length)
        {
            if (said[at] is '/' && (at is 0 || Breaks(said[at - 1])))
            {
                while (at < said.Length && !Breaks(said[at]))
                {
                    at++;
                }

                kept.Append(InsteadOfAPath);

                continue;
            }

            kept.Append(said[at]);
            at++;
        }

        return kept.ToString();
    }

    private static bool Breaks(char letter)
        => char.IsWhiteSpace(letter) || letter is '\'' or '"' or '(' or '[' or ')' or ']' or ',';
}

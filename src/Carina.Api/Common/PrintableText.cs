namespace Carina.Api.Common;

public static class PrintableText
{
    public const string Unsaid = "-";

    public static string Of(string? said, int longest)
    {
        if (string.IsNullOrWhiteSpace(said))
        {
            return Unsaid;
        }

        ReadOnlySpan<char> kept = said.AsSpan().Trim(' ');
        ReadOnlySpan<char> cut = kept.Length > longest ? kept[..longest] : kept;

        return string.Create(cut.Length, cut, static (plain, from) =>
        {
            for (int at = 0; at < from.Length; at++)
            {
                plain[at] = from[at] is >= ' ' and <= '~' ? from[at] : '?';
            }
        });
    }
}

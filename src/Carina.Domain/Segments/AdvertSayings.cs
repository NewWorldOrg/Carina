using System.Text.RegularExpressions;

namespace Carina.Domain.Segments;

public static partial class AdvertSayings
{
    public const string Sponsors = "スポンサーの提供で";

    public static readonly IReadOnlyList<string> WaysToCall = ["0120", "0570", "0800", "フリーダイヤル", "フリーコール"];

    public static bool ThankTheSponsors(string heard) => ProgrammeNames.Told(heard).Contains(Sponsors, StringComparison.Ordinal);

    public static bool SellByPhone(string heard)
    {
        string told = ProgrammeNames.Told(heard);

        return Price().IsMatch(told) && WaysToCall.Any(way => told.Contains(way, StringComparison.Ordinal));
    }

    [GeneratedRegex("[0-9千万億]円", RegexOptions.CultureInvariant)]
    private static partial Regex Price();
}

using System.Text.RegularExpressions;

namespace Carina.Domain.Segments;

public static partial class AdvertSayings
{
    public const string Sponsors = "スポンサーの提供で";

    public const string PriceTold = "[0-9千万億]円";

    public const string WayToCall = "(?<![0-9])0(?:120|570|800)の?[0-9]{3}|フリーダイヤル|フリーコール";

    public static bool ThankTheSponsors(string heard) => ProgrammeNames.Told(heard).Contains(Sponsors, StringComparison.Ordinal);

    public static bool SellByPhone(string heard)
    {
        string told = ProgrammeNames.Told(heard);

        return Price().IsMatch(told) && Call().IsMatch(told);
    }

    [GeneratedRegex(PriceTold, RegexOptions.CultureInvariant)]
    private static partial Regex Price();

    [GeneratedRegex(WayToCall, RegexOptions.CultureInvariant)]
    private static partial Regex Call();
}

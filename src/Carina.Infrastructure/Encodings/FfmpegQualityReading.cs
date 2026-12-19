using System.Globalization;
using System.Text.RegularExpressions;

using Carina.Domain.Encodings;

namespace Carina.Infrastructure.Encodings;

public static partial class FfmpegQualityReading
{
    public static double? Luma(string complained)
    {
        ArgumentNullException.ThrowIfNull(complained);

        Match said = LumaLine().Matches(complained).LastOrDefault() ?? Match.Empty;

        return said.Success
               && double.TryParse(said.Groups["luma"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double luma)
               && double.IsFinite(luma)
            ? luma
            : null;
    }

    public static string Version(string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        Match named = VersionLine().Match(said);

        return named.Success && named.Groups["version"].Value is { Length: > 0 and <= EncodeQualityCase.LongestVersion } version
            ? version
            : EncodeQualityCase.VersionUnread;
    }

    [GeneratedRegex(@"PSNR\s+y:(?<luma>[0-9]+(?:\.[0-9]+)?)\s", RegexOptions.CultureInvariant)]
    private static partial Regex LumaLine();

    [GeneratedRegex(@"^ffmpeg version (?<version>\S+)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex VersionLine();
}

using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Carina.Domain.Logs;

public sealed partial class LogRedaction
{
    public const string AddressKind = "ip";

    public const string HostKind = "host";

    public const string PathKind = "path";

    public const string TitleKind = "title";

    private const string LoopbackName = "localhost";

    private const string HostBefore = "(?<![A-Za-z0-9.-])";

    private const string HostAfter = @"(?![A-Za-z0-9-]|\.[A-Za-z0-9])";

    private const string AfterNoNumber = @"(?<![0-9][ \t])";

    private const int LongestExtension = 10;

    private const string PathBefore = @"(?<![\w.~/-])";

    private const string PathAfter = @"(?=$|[\s/""'`<>|:;,()\[\]{}]|\.(?:$|\s))(?:/[^\s/""'`<>|:;,()\[\]{}]+)*";

    private const string SourceLine = ":line ";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly Dictionary<(string Kind, string Value), string> given = [];

    private readonly Dictionary<string, int> counted = new(StringComparer.Ordinal);

    private readonly Regex? titles;

    private readonly Regex? hosts;

    private readonly Regex? labels;

    private readonly Regex? labelsInAnyCase;

    private readonly Regex? places;

    public LogRedaction(IEnumerable<string> titles, IEnumerable<string> hosts, IEnumerable<string> places)
    {
        ArgumentNullException.ThrowIfNull(titles);
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(places);

        this.titles = Alternation(titles.Where(title => !string.IsNullOrWhiteSpace(title)), RegexOptions.None, string.Empty, string.Empty);
        string[] named = [.. hosts.Where(IsNamedHost)];
        this.hosts = Alternation(named.Where(host => host.Contains('.', StringComparison.Ordinal)), RegexOptions.IgnoreCase, HostBefore, HostAfter);
        string[] labelled = [.. named.Where(host => !host.Contains('.', StringComparison.Ordinal))];
        this.labels = Alternation(labelled, RegexOptions.None, HostBefore, HostAfter);
        this.labelsInAnyCase = Alternation(labelled, RegexOptions.IgnoreCase, HostBefore + AfterNoNumber, HostAfter);
        this.places = Alternation(
            places.Select(place => place.Trim().TrimEnd('/')).Where(place => place.Length > 1 && place.StartsWith('/')),
            RegexOptions.None,
            PathBefore,
            PathAfter);
    }

    public string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        string redacted = titles?.Replace(text, found => Mark(TitleKind, found.Value)) ?? text;
        redacted = UrlHost().Replace(redacted, UrlHosted);
        redacted = hosts?.Replace(redacted, found => Mark(HostKind, found.Value.ToLowerInvariant())) ?? redacted;
        redacted = labels?.Replace(redacted, found => Mark(HostKind, found.Value.ToLowerInvariant())) ?? redacted;
        redacted = labelsInAnyCase?.Replace(redacted, found => Mark(HostKind, found.Value.ToLowerInvariant())) ?? redacted;
        redacted = Address().Replace(redacted, Addressed);
        string placed = redacted;
        redacted = places?.Replace(placed, found => Pathed(found, placed)) ?? redacted;
        string homed = redacted;

        return HomePath().Replace(homed, found => Pathed(found, homed));
    }

    private static bool IsNamedHost(string host)
        => !string.IsNullOrWhiteSpace(host)
            && !host.StartsWith('/')
            && !IPAddress.TryParse(host, out _)
            && !string.Equals(host, LoopbackName, StringComparison.OrdinalIgnoreCase);

    private static Regex? Alternation(IEnumerable<string> values, RegexOptions options, string before, string after)
    {
        string[] said =
        [
            .. values
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(value => value.Length)
                .ThenBy(value => value, StringComparer.Ordinal),
        ];

        return said.Length is 0
            ? null
            : new Regex(
                $"{before}(?:{string.Join('|', said.Select(Regex.Escape))}){after}",
                options | RegexOptions.CultureInvariant,
                Patience);
    }

    private string UrlHosted(Match found)
    {
        string host = found.Groups["host"].Value;

        return IsNamedHost(host)
            ? found.Groups["head"].Value + Mark(HostKind, host.ToLowerInvariant())
            : found.Value;
    }

    private string Addressed(Match found)
    {
        if (!IPAddress.TryParse(found.Value.Split('%')[0], out IPAddress? address))
        {
            return found.Value;
        }

        IPAddress plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        return IPAddress.IsLoopback(plain) ? found.Value : Mark(AddressKind, plain.ToString());
    }

    private string Pathed(Match found, string text)
    {
        string path = found.Value.TrimEnd('.');
        bool source = text.AsSpan(found.Index + found.Length).StartsWith(SourceLine, StringComparison.Ordinal);

        return source
            ? found.Value
            : Mark(PathKind, path) + ExtensionOf(path) + found.Value[path.Length..];
    }

    private static string ExtensionOf(string path)
    {
        string last = path[(path.LastIndexOf('/') + 1)..];
        int dot = last.LastIndexOf('.');
        string extension = dot > 0 ? last[dot..] : string.Empty;

        return extension.Length is > 1 and <= LongestExtension + 1 && extension[1..].All(char.IsAsciiLetterOrDigit)
            ? extension
            : string.Empty;
    }

    private string Mark(string kind, string value)
    {
        if (given.TryGetValue((kind, value), out string? mark))
        {
            return mark;
        }

        int number = counted.GetValueOrDefault(kind) + 1;
        counted[kind] = number;
        string made = $"<{kind}-{number.ToString(CultureInfo.InvariantCulture)}>";
        given[(kind, value)] = made;

        return made;
    }

    [GeneratedRegex(
        @"(?<head>\b[A-Za-z][A-Za-z0-9+.-]*://(?:[^@/\s]+@)?)(?!unix:/)(?<host>[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)*)",
        RegexOptions.CultureInvariant,
        5000)]
    private static partial Regex UrlHost();

    [GeneratedRegex(
        @"(?<![0-9A-Za-z_:.])(?:[0-9A-Fa-f]{1,4})?(?::[0-9A-Fa-f]{0,4}){2,7}(?:(?<=:)(?:[0-9]{1,3}\.){3}[0-9]{1,3})?(?:%[0-9A-Za-z]+)?(?![0-9A-Za-z_:]|\.[0-9])"
        + @"|(?<![0-9A-Za-z_.])(?!(?<=\bVersion=)(?:[0-9]{1,5}\.){3}[0-9]{1,5}, Culture=)(?:(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])(?![0-9A-Za-z_]|\.[0-9])",
        RegexOptions.CultureInvariant,
        5000)]
    private static partial Regex Address();

    [GeneratedRegex(
        @"(?<![\w.~/-])/home(?:/[^\s/""'`<>|:;,()\[\]{}]+)+",
        RegexOptions.CultureInvariant,
        5000)]
    private static partial Regex HomePath();
}

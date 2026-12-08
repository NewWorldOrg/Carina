using System.Globalization;

namespace Carina.Domain.Base;

public static class ProgrammeExit
{
    private const int SignalBase = 128;

    private static readonly IReadOnlyDictionary<int, string> Signals = new Dictionary<int, string>
    {
        [1] = "SIGHUP",
        [2] = "SIGINT",
        [6] = "SIGABRT",
        [9] = "SIGKILL",
        [11] = "SIGSEGV",
        [13] = "SIGPIPE",
        [15] = "SIGTERM",
    };

    public static bool Signalled(int code) => Signals.ContainsKey(code - SignalBase);

    public static string Of(int? code) => code is { } told ? Of(told) : string.Empty;

    public static string Of(int code)
        => Signals.TryGetValue(code - SignalBase, out string? signal)
            ? string.Create(CultureInfo.InvariantCulture, $"{code}, the code of a programme ended by signal {code - SignalBase} ({signal})")
            : code.ToString(CultureInfo.InvariantCulture);
}

using System.Globalization;

using Carina.Domain.Base;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Encodings;

public static class ProbeComplaint
{
    public const int Longest = 500;

    public static string Of(ProgrammeSaid said)
    {
        ArgumentNullException.ThrowIfNull(said);

        if (said.ExitCode is 0)
        {
            return "the probe exited 0 and what it said could not be read";
        }

        string ended = said.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? said.Fault?.ToString() ?? "nothing said";

        return $"the probe ended with {ended}: {ProgrammeNote.Of(said.Complained, Longest)}";
    }
}

using System.Globalization;

using Carina.Domain.Machines;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Streaming;

public static class FfprobeFileStart
{
    public const string Key = "start_time";

    public static readonly TimeSpan FurthestAClockIsBelieved = TimeSpan.FromSeconds(10);

    public static async Task<FileStartReading> ReadAsync(MachineSettings machine, string source, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(machine);

        StreamSource file = new(source);
        ProgrammeSaid said = await AskAsync(FfprobeInvocation.Start(file));

        if (Of(said) is not { } start)
        {
            return new FileStartReading(null, TimeSpan.Zero, said);
        }

        ProgrammeSaid whole = await AskAsync(FfprobeInvocation.StartOfWhatArrivedWhole(file));

        if (whole.ExitCode is not 0)
        {
            return new FileStartReading(null, TimeSpan.Zero, whole);
        }

        return Of(whole) is { } later && later - start > FurthestAClockIsBelieved
            ? new FileStartReading(later, later - start, whole)
            : new FileStartReading(start, TimeSpan.Zero, said);

        Task<ProgrammeSaid> AskAsync(IReadOnlyList<string> arguments)
            => AnotherProgramme.SayAsync(machine.Prober, arguments, machine.LongestRead, clock, cancellationToken);
    }

    public static TimeSpan? Of(ProgrammeSaid said)
    {
        ArgumentNullException.ThrowIfNull(said);

        if (said.ExitCode is not 0)
        {
            return null;
        }

        string? named = said.Said
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith(Key + "=", StringComparison.Ordinal))
            .Select(line => line[(Key.Length + 1)..])
            .FirstOrDefault();

        return double.TryParse(named, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && double.IsFinite(seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }
}

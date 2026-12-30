using System.Globalization;

using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Encodings;

public sealed class FfprobeSourceLength(MachineSettings settings, TimeProvider clock) : ISourceLengthReader
{
    public const string Key = "duration";

    public async Task<SourceLengthReading> ReadAsync(string source, bool onlyWhatArrivedWhole, CancellationToken cancellationToken)
    {
        ProgrammeSaid said = await AnotherProgramme.SayAsync(
            settings.Prober,
            FfprobeLengthInvocation.Arguments(source, onlyWhatArrivedWhole),
            settings.LongestRead,
            clock,
            cancellationToken);

        if (said.Fault is ProgrammeFault.ProgrammeMissing)
        {
            return SourceLengthReading.Unanswered(SourceLengthFault.ProgrammeMissing, said.Complained);
        }

        if (said.Fault is ProgrammeFault.TimedOut)
        {
            return SourceLengthReading.Unanswered(SourceLengthFault.TimedOut, said.Complained);
        }

        if (said.ExitCode is not 0)
        {
            return SourceLengthReading.Refused(said.ExitCode!.Value, said.Complained);
        }

        return Measured(said.Said) is { } length
            ? SourceLengthReading.Read(length)
            : SourceLengthReading.Unanswered(
                SourceLengthFault.SaidNothing,
                $"the programme exited 0 and named no '{Key}' this could be read as a length");
    }

    private static TimeSpan? Measured(string answer)
    {
        foreach (FfprobeRecord record in FfprobeRecords.From(answer))
        {
            if (record.Value(Key) is { } said && Parsed(said) is { } length)
            {
                return length;
            }
        }

        return null;
    }

    private static TimeSpan? Parsed(string said)
        => double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : null;
}

using System.Globalization;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Encodings;

public sealed class FfprobeSourceHead(MachineSettings settings, TimeProvider clock) : ISourceHeadReader
{
    public const string StartKey = "start_time";

    public const string PictureKey = "best_effort_timestamp_time";

    public const string ChannelsKey = "channels";

    public const string IndexKey = "index";

    private const int LongestComplaint = 500;

    public async Task<SourceHeadReading> ReadAsync(string source, ServiceId service, CancellationToken cancellationToken)
    {
        ProgrammeSaid said = await SayAsync(FfprobeHeadInvocation.Arguments(source, service), cancellationToken);

        if (said.Fault is ProgrammeFault.ProgrammeMissing)
        {
            return SourceHeadReading.Unanswered(SourceHeadFault.ProgrammeMissing, said.Complained);
        }

        if (said.Fault is ProgrammeFault.TimedOut)
        {
            return SourceHeadReading.Unanswered(SourceHeadFault.TimedOut, said.Complained);
        }

        if (said.ExitCode is not 0)
        {
            return SourceHeadReading.Refused(said.ExitCode!.Value, said.Complained);
        }

        IReadOnlyList<FfprobeRecord> records = FfprobeRecords.From(said.Said);
        TimeSpan? start = First(records, StartKey);
        TimeSpan? picture = First(records, PictureKey);

        if (start is not { } begins)
        {
            return SourceHeadReading.Unanswered(
                SourceHeadFault.SaidNothing,
                $"the programme exited 0 and named no '{StartKey}' this could be read as where the source begins");
        }

        if (picture is not { } first)
        {
            return SourceHeadReading.Unanswered(
                SourceHeadFault.SaidNothing,
                $"the programme exited 0 and decoded no picture in the first {FfprobeHeadInvocation.ReadFor.TotalSeconds:0} s of the source");
        }

        if (first < begins)
        {
            return SourceHeadReading.Unanswered(
                SourceHeadFault.SaidNothing,
                $"the programme placed the first picture at {first.TotalSeconds:0.######} s, before the source begins at {begins.TotalSeconds:0.######} s");
        }

        ProgrammeSaid sounds = await SayAsync(FfprobeHeadInvocation.Sounds(source, service), cancellationToken);

        if (sounds.Fault is { } fault)
        {
            return SourceHeadReading.Read(begins, first).WithItsSoundsUnread($"the prober was not heard out ({fault}): {ProgrammeNote.Of(sounds.Complained, LongestComplaint)}");
        }

        if (sounds.ExitCode is not 0)
        {
            return SourceHeadReading.Read(begins, first).WithItsSoundsUnread($"the prober exited {ProgrammeExit.Of(sounds.ExitCode)}: {ProgrammeNote.Of(sounds.Complained, LongestComplaint)}");
        }

        return SourceHeadReading.Read(begins, first, SoundsCarried(FfprobeRecords.From(sounds.Said)));
    }

    public static IReadOnlyList<int> SoundsCarried(IReadOnlyList<FfprobeRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        return
        [
            .. records
                .Where(record => record.Holds(IndexKey))
                .DistinctBy(record => record.Value(IndexKey))
                .Select((record, ordinal) => (Channels: record.Value(ChannelsKey), Ordinal: ordinal))
                .Where(sound => int.TryParse(sound.Channels, NumberStyles.None, CultureInfo.InvariantCulture, out int channels) && channels > 0)
                .Select(sound => sound.Ordinal),
        ];
    }



    private Task<ProgrammeSaid> SayAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => AnotherProgramme.SayAsync(settings.Prober, arguments, settings.LongestRead, clock, cancellationToken);

    private static TimeSpan? First(IReadOnlyList<FfprobeRecord> records, string key)
    {
        foreach (FfprobeRecord record in records)
        {
            if (record.Value(key) is { } said && Parsed(said) is { } moment)
            {
                return moment;
            }
        }

        return null;
    }

    private static TimeSpan? Parsed(string said)
        => double.TryParse(said, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && double.IsFinite(seconds)
            && seconds > -EncodeTimeline.OneTurnOfTheClock.TotalSeconds
            ? TimeSpan.FromSeconds(seconds)
            : null;
}

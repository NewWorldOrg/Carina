using Carina.Domain.Base;

namespace Carina.Domain.Encodings;

public enum SourceHeadFault
{
    ProgrammeMissing = 1,

    TimedOut = 2,

    Refused = 3,

    SaidNothing = 4,
}

public sealed record SourceHeadReading
{
    private SourceHeadReading(
        TimeSpan? start,
        TimeSpan? firstPicture,
        IReadOnlyList<int> soundsCarried,
        SourceHeadFault? fault,
        int? exitCode,
        string note,
        TimeSpan passedOver = default,
        string? soundsUnread = null)
    {
        PassedOver = passedOver;
        SoundsUnread = soundsUnread;
        Start = start;
        FirstPicture = firstPicture;
        SoundsCarried = soundsCarried;
        Fault = fault;
        ExitCode = exitCode;
        Note = note;
    }

    public TimeSpan? Start { get; }

    public TimeSpan? FirstPicture { get; }

    public IReadOnlyList<int> SoundsCarried { get; }

    public SourceHeadFault? Fault { get; }

    public int? ExitCode { get; }

    public string Note { get; }

    public TimeSpan PassedOver { get; }

    public string? SoundsUnread { get; }

    public bool Measured => Start is not null && FirstPicture is not null;

    public TimeSpan? HeadSkip => Start is { } start && FirstPicture is { } first ? first - start : null;

    public static SourceHeadReading Read(TimeSpan start, TimeSpan firstPicture, IReadOnlyList<int>? soundsCarried = null, TimeSpan passedOver = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(start, -EncodeTimeline.OneTurnOfTheClock, nameof(start));
        ArgumentOutOfRangeException.ThrowIfLessThan(passedOver, TimeSpan.Zero);

        if (firstPicture < start)
        {
            throw new ArgumentOutOfRangeException(
                nameof(firstPicture),
                firstPicture,
                "The first picture of a source is not before the source begins.");
        }

        IReadOnlyList<int> carried = soundsCarried ?? [];

        if (carried.Any(ordinal => ordinal < 0) || carried.Distinct().Count() != carried.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(soundsCarried),
                soundsCarried,
                "A sound that carries something is named once, by where it stands among the programme's sounds.");
        }

        return new SourceHeadReading(start, firstPicture, [.. carried.Order()], null, null, string.Empty, passedOver);
    }

    public SourceHeadReading WithItsSoundsUnread(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        if (!Measured)
        {
            throw new InvalidOperationException("Only a head that was read says its sounds went unread.");
        }

        return new SourceHeadReading(Start, FirstPicture, [], null, null, string.Empty, PassedOver, Shortened(why));
    }

    public static SourceHeadReading Refused(int exitCode, string note)
    {
        if (exitCode is 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(exitCode),
                exitCode,
                "A programme that exited 0 was not refused by it.");
        }

        return new SourceHeadReading(null, null, [], SourceHeadFault.Refused, exitCode, Shortened(note));
    }

    public static SourceHeadReading Unanswered(SourceHeadFault fault, string note)
    {
        if (!Enum.IsDefined(fault))
        {
            throw new ArgumentOutOfRangeException(
                nameof(fault),
                fault,
                "A head goes unread for one of the reasons named here.");
        }

        if (fault is SourceHeadFault.Refused)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fault),
                fault,
                $"A programme that refused says with what code, so {nameof(Refused)} takes one.");
        }

        return new SourceHeadReading(null, null, [], fault, null, Shortened(note));
    }

    private static string Shortened(string note) => ProgrammeNote.Of(note, ProgrammeNote.Longest);
}

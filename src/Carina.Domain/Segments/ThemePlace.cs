namespace Carina.Domain.Segments;

public sealed record ThemePlace(SegmentKind Kind, TimeSpan Starts, TimeSpan Ends)
{
    public static readonly TimeSpan SameWithin = TimeSpan.FromSeconds(1);

    public TimeSpan SlotEnds { get; init; } = Ends;

    public bool IsTheSamePlaceAs(ThemePlace other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return (Starts - other.Starts).Duration() <= SameWithin && (SlotEnds - other.SlotEnds).Duration() <= SameWithin;
    }

    public bool HoldsMostOf(ThemePlace song)
    {
        ArgumentNullException.ThrowIfNull(song);

        TimeSpan from = Starts > song.Starts ? Starts : song.Starts;
        TimeSpan to = SlotEnds < song.Ends ? SlotEnds : song.Ends;

        return (to - from) * 2 > song.Ends - song.Starts;
    }
}

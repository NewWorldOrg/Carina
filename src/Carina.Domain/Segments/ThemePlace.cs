namespace Carina.Domain.Segments;

public sealed record ThemePlace(SegmentKind Kind, TimeSpan Starts, TimeSpan Ends)
{
    public static readonly TimeSpan SameWithin = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan BesideAVoice = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan ShortestWithoutVoices = TimeSpan.FromSeconds(10);

    public TimeSpan SlotEnds { get; init; } = Ends;

    public double Chance { get; init; } = 1;

    public bool IsByCaption { get; init; }

    public IReadOnlyList<SoundSpan> Voices { get; init; } = [];

    public TimeSpan EndsOff(TimeSpan at) => new[] { Ends, SlotEnds }.Min(end => (end - at).Duration());

    public bool IsTheSamePlaceAs(ThemePlace other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return IsWithin(Starts, other.Starts) && IsWithin(SlotEnds, other.SlotEnds);
    }

    public bool IsShownAs(ThemePlace other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return IsWithin(Starts, other.Starts) && IsWithin(Ends, other.Ends);
    }

    public bool IsTheSameThemeAs(ThemePlace other) => IsTheSamePlaceAs(other) || IsShownAs(other);

    public bool HoldsMostOf(ThemePlace song)
    {
        ArgumentNullException.ThrowIfNull(song);

        TimeSpan from = Starts > song.Starts ? Starts : song.Starts;
        TimeSpan to = SlotEnds < song.Ends ? SlotEnds : song.Ends;

        return (to - from) * 2 > song.Ends - song.Starts;
    }

    public ThemePlace? WithoutVoices()
    {
        (TimeSpan starts, TimeSpan ends) = Voices
            .Select(voice => voice.Ends + BesideAVoice)
            .Where(at => at > Starts)
            .Prepend(Starts)
            .Select(at => (Starts: at, Ends: NextVoiceAfter(at)))
            .MaxBy(part => part.Ends - part.Starts);

        return ends - starts >= (IsByCaption ? ThemesByCaption.Shortest : ShortestWithoutVoices) ? this with { Starts = starts, Ends = ends } : null;
    }

    private TimeSpan NextVoiceAfter(TimeSpan at) => Voices.Where(voice => voice.Ends + BesideAVoice > at).Select(voice => voice.Starts - BesideAVoice).Append(Ends).Min();

    private static bool IsWithin(TimeSpan one, TimeSpan other) => (one - other).Duration() <= SameWithin;
}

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
        TimeSpan[] edges = [Starts, .. Voices.SelectMany(voice => new[] { voice.Starts - BesideAVoice, voice.Ends + BesideAVoice }), Ends];
        TimeSpan[] longest = edges.Chunk(2).MaxBy(part => part[1] - part[0])!;

        return longest[1] - longest[0] >= ShortestWithoutVoices ? this with { Starts = longest[0], Ends = longest[1] } : null;
    }

    private static bool IsWithin(TimeSpan one, TimeSpan other) => (one - other).Duration() <= SameWithin;
}

namespace Carina.Domain.Segments;

public sealed record HeardPlace
{
    public static readonly TimeSpan SameWithin = TimeSpan.FromSeconds(0.1);

    public HeardPlace(TimeSpan starts, TimeSpan ends, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(starts, TimeSpan.Zero);

        if (ends <= starts)
        {
            throw new ArgumentException("A place heard ends after it starts.", nameof(ends));
        }

        Starts = starts;
        Ends = ends;
        Text = string.Concat(text.Where(letter => !char.IsControl(letter))).Trim();
    }

    public TimeSpan Starts { get; }

    public TimeSpan Ends { get; }

    public string Text { get; }

    public bool HasWords => Text.Length > 0;

    public bool Is(PlaceToHear place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return (place.Starts - Starts).Duration() <= SameWithin && (place.Ends - Ends).Duration() <= SameWithin;
    }
}

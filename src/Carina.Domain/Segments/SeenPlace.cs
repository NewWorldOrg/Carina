namespace Carina.Domain.Segments;

public sealed record SeenPlace
{
    public SeenPlace(TimeSpan starts, TimeSpan ends, bool showsSponsors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(starts, TimeSpan.Zero);

        if (ends <= starts)
        {
            throw new ArgumentException("A place looked at ends after it starts.", nameof(ends));
        }

        Starts = starts;
        Ends = ends;
        ShowsSponsors = showsSponsors;
    }

    public TimeSpan Starts { get; }

    public TimeSpan Ends { get; }

    public bool ShowsSponsors { get; }

    public bool Is(PlaceToSee place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return (place.Starts - Starts).Duration() <= HeardPlace.SameWithin && (place.Ends - Ends).Duration() <= HeardPlace.SameWithin;
    }
}

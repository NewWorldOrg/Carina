namespace Carina.Domain.Segments;

public enum PlaceToHearReason
{
    InAdverts = 1,

    BesideAdverts = 2,

    MayBeALongAdvert = 3,

    InAdvertsAtTheStart = 4,
}

public sealed record PlaceToHear(TimeSpan Starts, TimeSpan Ends, PlaceToHearReason Reason);

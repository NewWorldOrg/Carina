namespace Carina.Domain.Segments;

public static class LongAdverts
{
    public static readonly TimeSpan LongerThan = (SegmentGrid.Step * AdvertsByLength.LongestSteps) + AdvertsByLength.Tolerance;

    public static readonly TimeSpan Longest = AdvertRules.LongestAdvert;

    public static IReadOnlyList<PiecesToHear> Choose(IReadOnlyList<BoundaryCandidate> candidates, int starts, Func<int, bool> isUndecided, Func<int, int, bool> mayBeAnAdvert)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(isUndecided);
        ArgumentNullException.ThrowIfNull(mayBeAnAdvert);

        List<PiecesToHear> found = [];
        int from = starts;

        while (from < candidates.Count - 1)
        {
            PiecesToHear? advert = From(from, candidates, isUndecided, mayBeAnAdvert);

            if (advert is not null)
            {
                found.Add(advert);
            }

            from = advert?.End ?? from + 1;
        }

        return found;
    }

    private static PiecesToHear? From(int first, IReadOnlyList<BoundaryCandidate> candidates, Func<int, bool> isUndecided, Func<int, int, bool> mayBeAnAdvert)
    {
        if (!AdvertsByLength.MayEndAnAdvert(candidates[first]))
        {
            return null;
        }

        TimeSpan from = candidates[first].Cut!.At;

        return Enumerable.Range(first + 1, candidates.Count - first - 1)
            .TakeWhile(end => isUndecided(end - 1))
            .Where(end => AdvertsByLength.MayEndAnAdvert(candidates[end]))
            .Select(end => new PiecesToHear(first, end, new PlaceToHear(from, candidates[end].Cut!.At, PlaceToHearReason.MayBeALongAdvert)))
            .TakeWhile(pieces => LengthOf(pieces) <= Longest)
            .FirstOrDefault(pieces => IsAsLongAsALongAdvert(LengthOf(pieces)) && mayBeAnAdvert(pieces.First, pieces.End));
    }

    private static TimeSpan LengthOf(PiecesToHear pieces) => pieces.Place.Ends - pieces.Place.Starts;

    private static bool IsAsLongAsALongAdvert(TimeSpan length) => length > LongerThan && SegmentGrid.IsAMultiple(length, length, AdvertsByLength.Tolerance);
}

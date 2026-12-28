namespace Carina.Domain.Segments;

public static class SponsorLetters
{
    public const int Version = 1;

    public const int LowestRank = 2;

    public static bool AreShown(IReadOnlyList<GreyPicture> pictures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pictures);

        Found[] found = [.. pictures.SelectMany((picture, at) => SponsorLettersSearch.In(picture, cancellationToken).Select(place => new Found(at, picture, place)))];
        Found[] staying = [.. found.Where(one => found.Any(one.StaysAs))];

        if (staying.Length is 0)
        {
            return false;
        }

        IReadOnlyList<int> ranks = LetterRanking.Of([.. staying.SelectMany(one => one.Letters())], LetterShapes.All, LowestRank, cancellationToken);
        Found[] read = [.. staying.Where((_, at) => ranks[at * 2] <= LowestRank && ranks[(at * 2) + 1] <= LowestRank)];

        return read.Any(one => read.Any(one.StaysAs));
    }

    private sealed record Found(int At, GreyPicture Picture, SponsorLettersPlace Place)
    {
        public bool StaysAs(Found other) => At != other.At && Place.IsTheSameAs(other.Place);

        public LetterSeen[] Letters() => [Seen(SponsorLettersSearch.First, 0), Seen(SponsorLettersSearch.Second, Place.Gap)];

        private LetterSeen Seen(char letter, int gap)
        {
            double times = (double)Picture.Width / LetterEdges.Width;

            return new LetterSeen(Picture, letter, (Place.CentreX + gap) * times, Place.CentreY * times, Place.Size * times, times);
        }
    }
}

using Carina.Domain.Encodings;

namespace Carina.TestSupport;

public static class SearchedEncodeQuality
{
    public const double SizeRatio = 0.5;

    public const double SecondsPerMinute = 9.5;

    public static IReadOnlyList<double> DeltasThatHold { get; } = [-0.1, -0.2];

    public static EncodeQualitySearch Below() => Held(EncodeQualitySearch.Finest - 1);

    public static EncodeQualitySearch Held(int coarsestThatHolds, double secondsPerMinute = SecondsPerMinute)
    {
        EncodeQualitySearch search = EncodeQualitySearch.Begin();

        while (search.Next is { } quantiser)
        {
            search = search.After(new EncodeQualityTrial(
                quantiser,
                quantiser <= coarsestThatHolds ? DeltasThatHold : [-0.6, -0.7],
                SizeRatio,
                secondsPerMinute));
        }

        return search;
    }
}

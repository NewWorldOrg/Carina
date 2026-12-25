namespace Carina.Domain.Segments;

public static class ThemeExamples
{
    public const double MostOfASeries = 4;

    public static readonly TimeSpan AtThePlaceWithin = TimeSpan.FromSeconds(1.2);

    public static readonly TimeSpan MostInThePlace = TimeSpan.FromSeconds(5);

    public static IReadOnlyList<ThemeExample> Of(ThemeQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);

        if (question.Decided is not { } place)
        {
            return question.Viewed;
        }

        if (question.Candidates.Count is 0)
        {
            return [];
        }

        ThemeCandidate nearest = question.Candidates.MinBy(candidate => (Off(candidate.Place, place), (candidate.Place.SlotEnds - place.Ends).Duration()))!;
        ThemeExample there = Off(nearest.Place, place) <= AtThePlaceWithin ? Answered(question.Candidates, nearest, 1) : new ThemeExample(question.Candidates, null, 1);
        IReadOnlyList<ThemeCandidate> elsewhere = Elsewhere(question.Candidates, place);

        return elsewhere.Count is 0 ? [there] : [there, new ThemeExample(elsewhere, null, 1)];
    }

    public static ThemeExample Answered(IReadOnlyList<ThemeCandidate> candidates, ThemeCandidate right, double weight)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(right);

        ThemeCandidate[] others = [.. candidates.Where(candidate => ReferenceEquals(candidate, right) || !candidate.Place.IsTheSameThemeAs(right.Place))];

        return new ThemeExample(others, Array.FindIndex(others, candidate => ReferenceEquals(candidate, right)), weight);
    }

    public static IReadOnlyList<ThemeCandidate> Elsewhere(IReadOnlyList<ThemeCandidate> candidates, ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(place);

        return [.. candidates.Where(candidate => Shared(candidate.Place, place) <= MostInThePlace)];
    }

    public static IReadOnlyList<ThemeExample> Balanced(IReadOnlyList<ThemeExample> series)
    {
        ArgumentNullException.ThrowIfNull(series);

        Dictionary<bool, double> weights = series.GroupBy(example => example.Answer is null).ToDictionary(answer => answer.Key, answer => answer.Sum(example => example.Weight));

        return [.. series.Select(example => weights[example.Answer is null] is double all && all > MostOfASeries ? example with { Weight = example.Weight * MostOfASeries / all } : example)];
    }

    private static TimeSpan Off(ThemePlace candidate, ThemePlace place)
    {
        TimeSpan starts = (candidate.Starts - place.Starts).Duration();
        TimeSpan ends = candidate.EndsOff(place.Ends);

        return starts > ends ? starts : ends;
    }

    private static TimeSpan Shared(ThemePlace candidate, ThemePlace place)
        => (candidate.SlotEnds < place.SlotEnds ? candidate.SlotEnds : place.SlotEnds) - (candidate.Starts > place.Starts ? candidate.Starts : place.Starts);
}

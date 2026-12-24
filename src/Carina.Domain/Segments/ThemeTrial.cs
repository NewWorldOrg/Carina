namespace Carina.Domain.Segments;

public sealed record ThemeTrial(ThemeModel Model, LearningFigures Figures)
{
    public const int MostOfASeries = 4;

    public const int ShareDigits = 9;

    public static ThemeTrial? Of(IReadOnlyList<ThemeQuestion> questions, SeriesLinks links)
    {
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentNullException.ThrowIfNull(links);

        IReadOnlyList<IReadOnlyList<ThemeQuestion>> works = links.GroupByWork(questions, question => question.Recording);
        IReadOnlyList<ThemeExample>[] taught = [.. works.Select(work => ThemeExamples.Balanced([.. work.SelectMany(ThemeExamples.Of)]))];
        ThemeExample[] all = [.. taught.SelectMany(examples => examples)];

        if (all.Length is 0)
        {
            return null;
        }

        Tried[] places = [.. works.SelectMany((work, at) => Answered(work, at, [.. taught.Where((_, other) => other != at).SelectMany(examples => examples)]))];

        return new ThemeTrial(ThemeLearning.Fit(all), new LearningFigures(Counted(places, SegmentKind.Opening), Counted(places, SegmentKind.Ending)));
    }

    private static IEnumerable<Tried> Answered(IReadOnlyList<ThemeQuestion> work, int series, ThemeExample[] others)
    {
        ThemeQuestion[] decided = [.. work.Where(question => question.Decided is not null)];

        if (others.Length is 0 || decided.Length is 0)
        {
            return [];
        }

        ThemeModel model = ThemeLearning.Fit(others);

        return decided.Select(question => new Tried(
            series,
            question.Kind,
            question.IsDecidedByOtherEpisodes,
            LearnedThemes.Shown(model, question.Candidates) is { } shown ? shown.Place.IsShownAs(question.Decided!) : null,
            LearnedThemes.Shown(model, ThemeExamples.Elsewhere(question.Candidates, question.Decided!)) is not null));
    }

    private static ThemeFigures? Counted(Tried[] places, SegmentKind kind)
    {
        IGrouping<int, Tried>[] all = [.. places.Where(place => place.Kind == kind).GroupBy(place => place.Series)];
        IGrouping<int, Tried>[] byOthers = [.. places.Where(place => place.Kind == kind && place.IsDecidedByOtherEpisodes).GroupBy(place => place.Series)];

        if (byOthers.Length is 0)
        {
            return null;
        }

        double right = byOthers.Sum(series => Weighed(series, place => place.Right is true));
        double misled = all.Sum(series => Weighed(series, place => place.IsMisled)) / all.Sum(series => Weighed(series, _ => true));
        double given = byOthers.Sum(series => Weighed(series, place => place.Right is not null)) + (misled * byOthers.Sum(series => Weighed(series, _ => true)));

        return new ThemeFigures(
            byOthers.Sum(series => Math.Min(series.Count(place => place.Right is true), MostOfASeries)),
            byOthers.Count(series => series.Any(place => place.Right is true)),
            right is 0 ? 0 : Math.Round(right / given, ShareDigits));
    }

    private static double Weighed(IGrouping<int, Tried> series, Func<Tried, bool> counted)
        => Math.Min(series.Count(), MostOfASeries) * series.Count(counted) / (double)series.Count();

    private sealed record Tried(int Series, SegmentKind Kind, bool IsDecidedByOtherEpisodes, bool? Right, bool IsMisled);
}

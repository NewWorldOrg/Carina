namespace Carina.Domain.Segments;

public static class ViewedThemes
{
    public const double SkippedWeight = 0.2;

    public const double ReturnedWeight = 0.2;

    public const double DismissedWeight = 0.1;

    public const double SoughtWeight = 0.1;

    public static readonly TimeSpan EndsWithin = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan StartsAfterThePress = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan MendsTheEnd = TimeSpan.FromSeconds(10);

    public static IReadOnlyList<ThemeExample> Of(SegmentKind kind, IReadOnlyList<ThemeCandidate> candidates, IReadOnlyList<ViewerAction> actions, IReadOnlyList<ViewerSeek> seeks)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(seeks);

        ViewerAction[] ordered = [.. actions.Where(action => action.Kind == kind).OrderBy(action => action.HappenedAt)];
        (ViewerAction Skip, ViewerAction Back)[] undone = Undone(ordered);
        ThemeExample?[] taught =
        [
            .. ordered.Where(action => action.Action is ViewerActionKind.Skipped && !undone.Any(pair => ReferenceEquals(pair.Skip, action))).Select(skip => Skipped(skip, candidates)),
            .. undone.Where(pair => pair.Back.To < pair.Skip.To - MendsTheEnd).Select(pair => None(pair.Skip, candidates, ReturnedWeight)),
            .. ordered.Where(action => action.Action is ViewerActionKind.Dismissed).Select(closed => None(closed, candidates, DismissedWeight)),
            .. ViewerSeeks.Kept(seeks).Select(seek => Sought(seek, candidates)),
        ];

        ThemeExample[] heaviestFirst = [.. taught.OfType<ThemeExample>().OrderByDescending(example => example.Weight)];

        return [.. heaviestFirst.Where((example, at) => !heaviestFirst.Take(at).Any(earlier => TeachTheSame(earlier, example)))];
    }

    private static (ViewerAction Skip, ViewerAction Back)[] Undone(ViewerAction[] ordered)
    {
        List<(ViewerAction Skip, ViewerAction Back)> undone = [];

        foreach (ViewerAction back in ordered.Where(action => action.Action is ViewerActionKind.Returned))
        {
            ViewerAction? skip = ordered.LastOrDefault(action => action.Action is ViewerActionKind.Skipped
                                                                 && action.HappenedAt <= back.HappenedAt
                                                                 && back.To < action.To
                                                                 && !undone.Any(pair => ReferenceEquals(pair.Skip, action)));

            if (skip is not null)
            {
                undone.Add((skip, back));
            }
        }

        return [.. undone];
    }

    private static ThemeExample? Skipped(ViewerAction skip, IReadOnlyList<ThemeCandidate> candidates)
    {
        ThemeCandidate[] there = There(skip, candidates);

        return there.Length is 0
            ? null
            : ThemeExamples.Answered(there, there.MinBy(candidate => (-candidate.Place.Starts, (candidate.Place.SlotEnds - skip.To).Duration()))!, SkippedWeight);
    }

    private static ThemeExample? None(ViewerAction button, IReadOnlyList<ThemeCandidate> candidates, double weight)
    {
        ThemeCandidate[] there = There(button, candidates);

        return there.Length is 0 ? null : new ThemeExample(there, null, weight);
    }

    private static ThemeCandidate[] There(ViewerAction button, IReadOnlyList<ThemeCandidate> candidates)
        => [.. candidates.Where(candidate => candidate.Place.Starts <= button.From + StartsAfterThePress && candidate.Place.EndsOff(button.To) <= EndsWithin)];

    private static ThemeExample? Sought(ViewerSeek seek, IReadOnlyList<ThemeCandidate> candidates)
    {
        TimeSpan reach = ViewerSeeks.Reach(seek.Means);
        ThemeCandidate[] there = [.. candidates.Where(candidate => (candidate.Place.Starts - seek.From).Duration() <= reach && candidate.Place.EndsOff(seek.To) <= reach)];

        return there.Length is 0
            ? null
            : ThemeExamples.Answered(
                there,
                there.MinBy(candidate => ((candidate.Place.Starts - seek.From).Duration() + candidate.Place.EndsOff(seek.To), (candidate.Place.SlotEnds - seek.To).Duration()))!,
                SoughtWeight);
    }

    private static bool TeachTheSame(ThemeExample one, ThemeExample other) => one.Answer == other.Answer && one.Candidates.SequenceEqual(other.Candidates);
}

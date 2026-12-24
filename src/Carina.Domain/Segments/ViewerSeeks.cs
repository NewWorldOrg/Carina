namespace Carina.Domain.Segments;

public static class ViewerSeeks
{
    public static TimeSpan Reach(SeekMeans means) => means switch
    {
        SeekMeans.Bar or SeekMeans.Key => TimeSpan.FromSeconds(8),
        SeekMeans.Step => TimeSpan.FromSeconds(10),
        SeekMeans.Chapter => TimeSpan.FromSeconds(2),
        _ => throw new ArgumentOutOfRangeException(nameof(means), means, "A seek is made by the bar, a step, a chapter or a key."),
    };

    public static IReadOnlyList<ViewerSeek> Kept(IReadOnlyList<ViewerSeek> seeks)
    {
        ArgumentNullException.ThrowIfNull(seeks);

        ViewerSeek[] ordered = [.. seeks.OrderBy(seek => seek.HappenedAt)];
        HashSet<ViewerSeek> cameBackFrom = new(ReferenceEqualityComparer.Instance);

        foreach (ViewerSeek back in ordered.Where(seek => seek.Action is SeekAction.Returned))
        {
            ViewerSeek? passed = ordered.LastOrDefault(seek => seek.Action is SeekAction.Forward
                                                               && seek.HappenedAt <= back.HappenedAt
                                                               && seek.From <= back.To
                                                               && back.To < seek.To
                                                               && !cameBackFrom.Contains(seek));

            if (passed is not null && back.To < passed.To - Reach(passed.Means))
            {
                cameBackFrom.Add(passed);
            }
        }

        return [.. ordered.Where(seek => seek.Action is SeekAction.Forward && !cameBackFrom.Contains(seek))];
    }
}

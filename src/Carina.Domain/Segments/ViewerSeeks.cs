namespace Carina.Domain.Segments;

public sealed record SeekSpan(TimeSpan Starts, TimeSpan Ends, double Weight, bool OverAdverts);

public sealed class ViewerSeeks
{
    public const double MostWeight = 0.1;

    public const double OneEndLeftWeight = 0.07;

    public const double BothEndsLeftWeight = 0.05;

    public static readonly TimeSpan ShortestSpan = TimeSpan.FromSeconds(10);

    private ViewerSeeks(IReadOnlyList<SeekSpan> spans, IReadOnlyList<TimeSpan> cameBackTo)
    {
        Spans = spans;
        CameBackTo = cameBackTo;
    }

    public static ViewerSeeks None { get; } = new([], []);

    public IReadOnlyList<SeekSpan> Spans { get; }

    public IReadOnlyList<TimeSpan> CameBackTo { get; }

    public static TimeSpan Reach(SeekMeans means) => means switch
    {
        SeekMeans.Bar or SeekMeans.Key => TimeSpan.FromSeconds(8),
        SeekMeans.Step => TimeSpan.FromSeconds(10),
        SeekMeans.Chapter => TimeSpan.FromSeconds(2),
        _ => throw new ArgumentOutOfRangeException(nameof(means), means, "A seek is made by the bar, a step, a chapter or a key."),
    };

    public static ViewerSeeks Read(
        IReadOnlyList<ViewerSeek> seeks,
        IReadOnlyList<BoundaryCandidate> candidates,
        SegmentThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(seeks);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(thresholds);

        if (seeks.Count is 0)
        {
            return None;
        }

        ViewerSeek[] ordered = [.. seeks.OrderBy(seek => seek.HappenedAt)];
        ViewerSeek[] returned = [.. ordered.Where(seek => seek.Action is SeekAction.Returned)];
        HashSet<ViewerSeek> cameBackFrom = new(ReferenceEqualityComparer.Instance);
        List<TimeSpan> cameBackTo = [];

        foreach (ViewerSeek back in returned)
        {
            ViewerSeek? passed = ordered.LastOrDefault(seek => seek.Action is SeekAction.Forward
                                                               && seek.HappenedAt <= back.HappenedAt
                                                               && seek.From <= back.To
                                                               && back.To < seek.To
                                                               && !cameBackFrom.Contains(seek));

            if (passed is not null && back.To >= passed.To - Reach(passed.Means))
            {
                continue;
            }

            if (passed is not null)
            {
                cameBackFrom.Add(passed);
            }

            cameBackTo.Add(back.To);
        }

        Reading reading = new([.. candidates.OrderBy(candidate => candidate.At)], thresholds);
        SeekSpan[] spans =
        [
            .. ordered
                .Where(seek => seek.Action is SeekAction.Forward && !cameBackFrom.Contains(seek))
                .Select(reading.Span)
                .OfType<SeekSpan>()
                .GroupBy(span => (span.Starts, span.Ends))
                .Select(same => same.MaxBy(span => span.Weight)!),
        ];

        return new ViewerSeeks(spans, cameBackTo);
    }

    public static SegmentKind? KindOf(SeekSpan span, IReadOnlyList<CatalogHeard> catalog)
    {
        ArgumentNullException.ThrowIfNull(span);
        ArgumentNullException.ThrowIfNull(catalog);

        SegmentKind? heard = MostOver(span.Starts, span.Ends, catalog.Where(stretch => stretch.Kind is not null).Select(stretch => (stretch.Starts, stretch.Ends, stretch.Kind!.Value)));

        if (heard is not null)
        {
            return heard is SegmentKind.Programme ? null : heard;
        }

        return span.OverAdverts ? SegmentKind.Break : null;
    }

    private static SegmentKind? MostOver(TimeSpan starts, TimeSpan ends, IEnumerable<(TimeSpan Starts, TimeSpan Ends, SegmentKind Kind)> stretches)
        => stretches
            .Where(stretch => stretch.Starts < ends && stretch.Ends > starts)
            .GroupBy(stretch => stretch.Kind)
            .Select(kind => (Kind: kind.Key, Covered: Covered(starts, ends, kind.Select(stretch => (stretch.Starts, stretch.Ends)))))
            .Where(kind => kind.Covered * 2 > ends - starts)
            .OrderByDescending(kind => kind.Covered)
            .Select(kind => (SegmentKind?)kind.Kind)
            .FirstOrDefault();

    private static TimeSpan Covered(TimeSpan starts, TimeSpan ends, IEnumerable<(TimeSpan Starts, TimeSpan Ends)> stretches)
    {
        TimeSpan covered = TimeSpan.Zero;
        TimeSpan reached = starts;

        foreach ((TimeSpan from, TimeSpan to) in stretches.OrderBy(stretch => stretch.Starts))
        {
            TimeSpan begins = from > reached ? from : reached;
            TimeSpan stops = to < ends ? to : ends;

            if (stops > begins)
            {
                covered += stops - begins;
                reached = stops;
            }
        }

        return covered;
    }

    private sealed class Reading(BoundaryCandidate[] candidates, SegmentThresholds thresholds)
    {
        private readonly AdvertShape shape = AdvertShape.Of(candidates, thresholds);

        private readonly TimeSpan tolerance = TimeSpan.FromSeconds(thresholds.GridToleranceSec);

        public SeekSpan? Span(ViewerSeek seek)
        {
            TimeSpan reach = Reach(seek.Means);
            BoundaryCandidate? head = Drawn(seek.From, reach, inwardIsLater: true);
            BoundaryCandidate? tail = Drawn(seek.To, reach, inwardIsLater: false);
            TimeSpan starts = head?.At ?? seek.From + reach;
            TimeSpan ends = tail?.At ?? seek.To - reach;

            if (ends - starts < ShortestSpan)
            {
                return null;
            }

            int left = (head is null ? 1 : 0) + (tail is null ? 1 : 0);
            double weight = left switch
            {
                0 => MostWeight,
                1 => OneEndLeftWeight,
                _ => BothEndsLeftWeight,
            };

            return new SeekSpan(starts, ends, weight, head is not null && tail is not null && OverAdverts(head, tail));
        }

        private BoundaryCandidate? Drawn(TimeSpan at, TimeSpan reach, bool inwardIsLater)
            => candidates
                .Where(candidate => (candidate.At - at).Duration() <= reach)
                .OrderByDescending(candidate => FacingAPod(candidate, inwardIsLater))
                .ThenByDescending(candidate => candidate.Strength)
                .ThenBy(candidate => (candidate.At - at).Duration())
                .ThenBy(candidate => candidate.At)
                .FirstOrDefault();

        private int FacingAPod(BoundaryCandidate candidate, bool inwardIsLater)
        {
            bool faces = candidates.Any(other => inwardIsLater ? AnAdvert(candidate, other) : AnAdvert(other, candidate));

            if (!faces)
            {
                return 0;
            }

            return candidates.Any(other => inwardIsLater ? AnAdvert(other, candidate) : AnAdvert(candidate, other)) ? 1 : 2;
        }

        private bool OverAdverts(BoundaryCandidate head, BoundaryCandidate tail)
        {
            int first = Array.IndexOf(candidates, head);
            int end = Array.IndexOf(candidates, tail);

            return end > first && shape.RuleOver(first, end - 1) is not AdvertShapeRule.None;
        }

        private bool AnAdvert(BoundaryCandidate head, BoundaryCandidate tail) => AdvertShape.IsAsLongAsAnAdvert(head, tail, tolerance);
    }
}

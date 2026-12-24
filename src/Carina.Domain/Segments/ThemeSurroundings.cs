namespace Carina.Domain.Segments;

public sealed class ThemeSurroundings
{
    public static readonly TimeSpan MostInAdverts = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan BesideAnAdvert = TimeSpan.FromSeconds(1);

    private readonly IReadOnlyList<AdvertStretch> adverts;

    private readonly bool genreIsKnown;

    private readonly TimeSpan length;

    private ThemeSurroundings(SegmentEvidence evidence, SegmentContext context, IReadOnlyList<AdvertCut> cuts, AdvertRules rules)
    {
        Cuts = cuts;
        Stretches = rules.Stretches;
        adverts = rules.Adverts;
        genreIsKnown = context.Genres.Count > 0;
        length = evidence.Length;
        ProgrammeStarts = context.ProgrammeStarts ?? TimeSpan.Zero;
        ProgrammeEnds = context.ProgrammeEnds ?? evidence.Length;
    }

    public static TimeSpan OutsideTheGuide => CatalogKinds.EdgeWithin;

    public static TimeSpan InsideTheGuide => CatalogKinds.ThemeEdgeWithin;

    public static TimeSpan BesideTheRecordingsEdge => BoundaryCandidates.MergedWithin;

    public IReadOnlyList<AdvertCut> Cuts { get; }

    public IReadOnlyList<AdvertStretch> Stretches { get; }

    public TimeSpan ProgrammeStarts { get; }

    public TimeSpan ProgrammeEnds { get; }

    public static ThemeSurroundings Of(SegmentEvidence evidence, SegmentContext context, IReadOnlyList<BoundaryCandidate> candidates, AdvertRules adverts)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(adverts);

        return new ThemeSurroundings(evidence, context, [.. candidates.Where(AdvertsByLength.MayEndAnAdvert).Select(candidate => candidate.Cut!)], adverts);
    }

    public SegmentKind? ThemeAt(TimeSpan starts, TimeSpan ends)
        => starts + ends < ProgrammeStarts + ProgrammeEnds ? OpeningAt(starts) : EndingAt(ends);

    public IEnumerable<TimeSpan> CutsWithin(TimeSpan starts, TimeSpan ends) => Cuts.Select(cut => cut.At).Where(at => at > starts && at < ends);

    public bool MayHoldAdverts(TimeSpan starts, TimeSpan ends) => AreAnAdvertAway(CutsWithin(starts, ends), starts, ends);

    public bool MayHoldAdverts(QuietPlace head, QuietPlace tail)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(tail);

        return AreAnAdvertAway(CutsWithin(head.Quiet.To, tail.Quiet.From), head.At, tail.At);
    }

    public bool ReachesIntoAdverts(ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return InAdverts(place.Starts, place.SlotEnds) > MostInAdverts;
    }

    public bool MayBeAPartBetweenAdverts(ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return !genreIsKnown
            && adverts.Any(advert => IsBeside(advert.Ends, place.Starts))
            && adverts.Any(advert => IsBeside(advert.Starts, place.SlotEnds));
    }

    public bool AdvertsEndBeside(TimeSpan at, TimeSpan within) => Stretches.Any(stretch => IsBeside(stretch.Ends, at, within));

    public bool AdvertsStartBeside(TimeSpan at, TimeSpan within) => Stretches.Any(stretch => IsBeside(stretch.Starts, at, within));

    public bool IsBetweenDigitalSilences(ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return IsAtADigitalSilence(place.Starts) && IsAtADigitalSilence(place.SlotEnds);
    }

    public ThemePlace UpToTheEdgesBeside(ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return place with
        {
            Starts = Beside(place.Starts, TimeSpan.Zero, Stretches.Select(stretch => stretch.Ends)),
            Ends = Beside(place.Ends, length, Stretches.Select(stretch => stretch.Starts)),
            SlotEnds = Beside(place.SlotEnds, length, Stretches.Select(stretch => stretch.Starts)),
        };
    }

    private static bool AreAnAdvertAway(IEnumerable<TimeSpan> cuts, TimeSpan starts, TimeSpan ends)
        => cuts.Any(at => AdvertsByLength.IsAsLongAsAnAdvert(at - starts) || AdvertsByLength.IsAsLongAsAnAdvert(ends - at));

    private TimeSpan Beside(TimeSpan at, TimeSpan recordingsEdge, IEnumerable<TimeSpan> advertEdges)
        => (at - recordingsEdge).Duration() <= BesideTheRecordingsEdge
            ? recordingsEdge
            : advertEdges.FirstOrDefault(edge => IsBeside(edge, at), at);

    private bool IsBeside(TimeSpan advertsEdge, TimeSpan at) => IsBeside(advertsEdge, at, BesideAnAdvert);

    private bool IsBeside(TimeSpan advertsEdge, TimeSpan at, TimeSpan within) => (advertsEdge - at).Duration() <= within || AreInOneSilence(advertsEdge, at);

    private bool AreInOneSilence(TimeSpan one, TimeSpan other) => Cuts.Any(cut => ThemesByLength.IsIn(one, cut) && ThemesByLength.IsIn(other, cut));

    private bool IsAtADigitalSilence(TimeSpan edge) => Cuts.Any(cut => ThemesByLength.IsIn(edge, cut));

    private SegmentKind? OpeningAt(TimeSpan starts)
        => starts >= ProgrammeStarts - OutsideTheGuide && starts <= ProgrammeStarts + InsideTheGuide ? SegmentKind.Opening : null;

    private SegmentKind? EndingAt(TimeSpan ends)
        => ends >= ProgrammeEnds - InsideTheGuide && ends <= ProgrammeEnds + OutsideTheGuide ? SegmentKind.Ending : null;

    private TimeSpan InAdverts(TimeSpan starts, TimeSpan ends)
        => Stretches
            .Where(stretch => stretch.Starts < ends && stretch.Ends > starts && !AreInOneSilence(stretch.Ends, starts) && !AreInOneSilence(stretch.Starts, ends))
            .Aggregate(TimeSpan.Zero, (total, stretch) => total + (stretch.Ends < ends ? stretch.Ends : ends) - (stretch.Starts > starts ? stretch.Starts : starts));
}

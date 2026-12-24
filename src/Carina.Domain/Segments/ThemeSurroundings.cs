namespace Carina.Domain.Segments;

public sealed class ThemeSurroundings
{
    public static readonly TimeSpan MostInAdverts = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan BesideAnAdvert = TimeSpan.FromSeconds(1);

    private readonly IReadOnlyList<AdvertStretch> stretches;

    private readonly IReadOnlyList<AdvertStretch> adverts;

    private readonly bool genreIsKnown;

    private readonly TimeSpan length;

    private readonly TimeSpan programmeStarts;

    private readonly TimeSpan programmeEnds;

    private ThemeSurroundings(SegmentEvidence evidence, SegmentContext context, IReadOnlyList<AdvertCut> cuts, AdvertRules rules)
    {
        Cuts = cuts;
        stretches = rules.Stretches;
        adverts = rules.Adverts;
        genreIsKnown = context.Genres.Count > 0;
        length = evidence.Length;
        programmeStarts = context.ProgrammeStarts ?? TimeSpan.Zero;
        programmeEnds = context.ProgrammeEnds ?? evidence.Length;
    }

    public static TimeSpan OutsideTheGuide => CatalogKinds.EdgeWithin;

    public static TimeSpan InsideTheGuide => CatalogKinds.ThemeEdgeWithin;

    public static TimeSpan BesideTheRecordingsEdge => BoundaryCandidates.MergedWithin;

    public IReadOnlyList<AdvertCut> Cuts { get; }

    public static ThemeSurroundings Of(SegmentEvidence evidence, SegmentContext context, IReadOnlyList<BoundaryCandidate> candidates, AdvertRules adverts)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(adverts);

        return new ThemeSurroundings(evidence, context, [.. candidates.Where(AdvertsByLength.MayEndAnAdvert).Select(candidate => candidate.Cut!)], adverts);
    }

    public SegmentKind? ThemeAt(TimeSpan starts, TimeSpan ends)
        => starts + ends < programmeStarts + programmeEnds ? OpeningAt(starts) : EndingAt(ends);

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

    public bool IsBetweenDigitalSilences(ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return IsAtADigitalSilence(place.Starts) && IsAtADigitalSilence(place.SlotEnds);
    }

    public ThemePlace UpToTheEdgesBeside(ThemePlace place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return new ThemePlace(
            place.Kind,
            Beside(place.Starts, TimeSpan.Zero, stretches.Select(stretch => stretch.Ends)),
            Beside(place.Ends, length, stretches.Select(stretch => stretch.Starts)));
    }

    private TimeSpan Beside(TimeSpan at, TimeSpan recordingsEdge, IEnumerable<TimeSpan> advertEdges)
        => (at - recordingsEdge).Duration() <= BesideTheRecordingsEdge
            ? recordingsEdge
            : advertEdges.FirstOrDefault(edge => IsBeside(edge, at), at);

    private bool IsBeside(TimeSpan advertsEdge, TimeSpan at) => (advertsEdge - at).Duration() <= BesideAnAdvert || AreInOneSilence(advertsEdge, at);

    private bool AreInOneSilence(TimeSpan one, TimeSpan other) => Cuts.Any(cut => ThemesByLength.IsIn(one, cut) && ThemesByLength.IsIn(other, cut));

    private bool IsAtADigitalSilence(TimeSpan edge) => Cuts.Any(cut => ThemesByLength.IsIn(edge, cut));

    private SegmentKind? OpeningAt(TimeSpan starts)
        => starts >= programmeStarts - OutsideTheGuide && starts <= programmeStarts + InsideTheGuide ? SegmentKind.Opening : null;

    private SegmentKind? EndingAt(TimeSpan ends)
        => ends >= programmeEnds - InsideTheGuide && ends <= programmeEnds + OutsideTheGuide ? SegmentKind.Ending : null;

    private TimeSpan InAdverts(TimeSpan starts, TimeSpan ends)
        => stretches
            .Where(stretch => stretch.Starts < ends && stretch.Ends > starts && !AreInOneSilence(stretch.Ends, starts) && !AreInOneSilence(stretch.Starts, ends))
            .Aggregate(TimeSpan.Zero, (total, stretch) => total + (stretch.Ends < ends ? stretch.Ends : ends) - (stretch.Starts > starts ? stretch.Starts : starts));
}

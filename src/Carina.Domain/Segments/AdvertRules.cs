namespace Carina.Domain.Segments;

public sealed class AdvertRules
{
    public const int LongestWithoutTheLogoSteps = 8;

    public const int LongestWithoutTheLogoInAnimeSteps = 5;

    public const int LongestCutByTheEdgeSteps = 2;

    public const int LongestBreakSteps = 20;

    public const double LeastGoneFromABreak = 0.7;

    public const double LeastGoneFromAPartOfABreak = 0.5;

    public const double SureOfAdverts = 0.9;

    public static readonly TimeSpan StationAnnouncement = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan Announcement = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan ShortPart = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan ShortTolerance = TimeSpan.FromSeconds(0.06);

    public static readonly TimeSpan ShortByPictureWithin = TimeSpan.FromSeconds(0.2);

    public static readonly TimeSpan SilenceOfItsOwn = TimeSpan.FromSeconds(0.2);

    public static readonly TimeSpan ShortestLead = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan EarliestAfterTheGuide = TimeSpan.FromSeconds(-1.5);

    public static readonly TimeSpan UsuallyAfterTheGuide = TimeSpan.FromSeconds(1.7);

    public static readonly TimeSpan LatestAfterTheGuide = TimeSpan.FromSeconds(2.8);

    public static readonly TimeSpan ProgrammeAfterTheGuidesEnd = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan MostOfAThemeInAdverts = TimeSpan.FromSeconds(1);

    private readonly IReadOnlyList<BoundaryCandidate> candidates;

    private readonly SegmentEvidence evidence;

    private readonly IReadOnlyList<CatalogHeard> catalog;

    private readonly TimeSpan[] hardChanges;

    private readonly AdvertRule[] rules;

    private readonly int starts;

    private readonly TimeSpan longestWithoutTheLogo;

    private AdvertRules(IReadOnlyList<BoundaryCandidate> candidates, SegmentEvidence evidence, SegmentContext context)
    {
        this.candidates = candidates;
        this.evidence = evidence;
        catalog = context.Catalog;
        hardChanges = [.. evidence.Changes(SponsorPictures.HardChange).Select(change => change.At)];
        longestWithoutTheLogo = context.MayBeAnime ? (SegmentGrid.Step * LongestWithoutTheLogoInAnimeSteps) + AdvertsByLength.Tolerance : LongestAdvert;

        IReadOnlyList<PlacedFrame> pictureChanges = evidence.Changes(ThemesByLength.LeastChange);

        starts = StartOfTheProgramme(context.ProgrammeStarts, pictureChanges);

        TimeSpan ends = context.ProgrammeEnds is { } guide ? guide + ProgrammeAfterTheGuidesEnd : evidence.Length;
        AdvertsByLength byLength = AdvertsByLength.Of(candidates, pictureChanges, IsTheProgramme, IsTheLogoDrawn);
        IReadOnlyList<(int First, int End)> runs = Runs(piece => byLength.RuleOf(piece) is not AdvertRule.None || byLength.IsAPreview(piece));
        AdvertStretch[] adverts = [.. runs.Select(run => new AdvertStretch(At(run.First), At(run.End)))];

        CornerLogo? logo = CornerLogo.Learn(evidence.Outlines, adverts, [.. runs.SelectMany(BetweenItsSilences)], [.. MayBeAdverts()], new AdvertStretch(At(starts), ends));

        Logo = logo?.Read(evidence.Outlines);
        ByLength = Logo is null ? byLength : AdvertsByLength.Of(candidates, pictureChanges, IsTheProgramme, IsTheLogoDrawn);
        ProgrammeFrom = starts > 0 ? candidates[starts].At : null;
        rules = [.. Enumerable.Range(0, Math.Max(0, candidates.Count - 1)).Select(ByLength.RuleOf)];

        Decide(0, starts, AdvertRule.BeforeTheProgramme);
        HeardElsewhere();
        BesideThePods();

        if (logo is { TellsAdverts: true } && !context.MayBeAnime)
        {
            BreaksWithoutTheLogo();
            BesideThePods();
        }

        BesideThePodsByThePicture();
        CutByTheEdge();

        IReadOnlyList<PiecesToHear> around = WordsAroundAdverts.Choose(candidates, rules, IsAPreview, starts, context.ProgrammeEnds ?? evidence.Length, context.NextProgrammeName is not null);

        IReadOnlyList<PiecesToHear> longOnes = LongAdverts.Choose(candidates, starts, IsUndecided, MayBeALongAdvert);

        PlacesToHear = [.. around.Concat(longOnes).Select(pieces => pieces.Place).OrderBy(place => place.Starts)];

        IReadOnlyList<PiecesToSee> screens = SponsorScreens.Choose(candidates, rules, starts);

        PlacesToSee = [.. screens.Select(pieces => pieces.Place)];
        SoldByPhone(longOnes, context);
        ByTheSponsorLetters(screens, context);
        ByTheWords(around, context);
        Stretches = StretchesOf(IsSkipped);
        Adverts = StretchesOf(piece => IsSkipped(piece) && rules[piece] is not AdvertRule.BeforeTheProgramme);
        Announcements = StretchesOf(piece => IsAPreview(piece) || IsAnnouncedByTheProgramme(piece));
    }

    public static TimeSpan LongestAdvert => (SegmentGrid.Step * LongestWithoutTheLogoSteps) + AdvertsByLength.Tolerance;

    public static TimeSpan LongestCutByTheEdge => (SegmentGrid.Step * LongestCutByTheEdgeSteps) + AdvertsByLength.Tolerance;

    public static TimeSpan LongestBreak => (SegmentGrid.Step * LongestBreakSteps) + AdvertsByLength.Tolerance;

    public static TimeSpan LeastUndecidedInABreak => ThemesByLength.Length + SegmentGrid.Step - AdvertsByLength.Tolerance;

    public AdvertsByLength ByLength { get; }

    public LogoSeconds? Logo { get; }

    public TimeSpan? ProgrammeFrom { get; }

    public IReadOnlyList<AdvertStretch> Stretches { get; }

    public IReadOnlyList<AdvertStretch> Adverts { get; }

    public IReadOnlyList<AdvertStretch> Announcements { get; }

    public IReadOnlyList<PlaceToHear> PlacesToHear { get; }

    public IReadOnlyList<PlaceToSee> PlacesToSee { get; }

    public static AdvertRules Of(IReadOnlyList<BoundaryCandidate> candidates, SegmentEvidence evidence, SegmentContext context)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(context);

        return new AdvertRules(candidates, evidence, context);
    }

    public AdvertRule RuleOf(int piece) => rules[piece];

    private int StartOfTheProgramme(TimeSpan? guide, IReadOnlyList<PlacedFrame> pictureChanges)
    {
        if (guide is not { } start || start < ShortestLead)
        {
            return 0;
        }

        int[] inside = [.. Enumerable.Range(1, Math.Max(0, candidates.Count - 2))];

        IEnumerable<(int Candidate, TimeSpan At)> silences = inside
            .Where(at => AdvertsByLength.MayEndAnAdvert(candidates[at]))
            .Select(at => (at, At(at)));
        IEnumerable<(int Candidate, TimeSpan At)> pauses = evidence.Quiets(QuietPlace.Dbfs, AdvertsByLength.CutFor, AdvertsByLength.LongestCut)
            .Where(quiet => IsByTheGuide(quiet.Middle, start) && pictureChanges.Any(change => ThemesByLength.IsIn(change.At, quiet)))
            .SelectMany(quiet => inside.Where(at => At(at) >= quiet.From && At(at) <= quiet.To).Select(at => (at, quiet.Middle)));

        return NearestToTheUsualStart(silences, start) ?? NearestToTheUsualStart(pauses, start) ?? 0;
    }

    private static int? NearestToTheUsualStart(IEnumerable<(int Candidate, TimeSpan At)> places, TimeSpan guide)
        => places
            .Where(place => IsByTheGuide(place.At, guide))
            .OrderBy(place => (place.At - guide - UsuallyAfterTheGuide).Duration())
            .Select(place => (int?)place.Candidate)
            .FirstOrDefault();

    private static bool IsByTheGuide(TimeSpan at, TimeSpan guide) => at - guide >= EarliestAfterTheGuide && at - guide <= LatestAfterTheGuide;

    private IEnumerable<AdvertStretch> MayBeAdverts()
    {
        TimeSpan[] silences = [.. candidates.Where(AdvertsByLength.MayEndAnAdvert).Select(candidate => candidate.Cut!.At)];

        return silences.SelectMany((from, first) => silences
            .Skip(first + 1)
            .TakeWhile(to => to - from <= LongestAdvert)
            .Where(to => SegmentGrid.IsAMultiple(to - from, to - from, AdvertsByLength.Tolerance))
            .Select(to => new AdvertStretch(from, to)));
    }

    private IEnumerable<AdvertStretch> BetweenItsSilences((int First, int End) run)
    {
        int[] silences = [.. Enumerable.Range(run.First, run.End - run.First).Where(at => at == run.First || AdvertsByLength.MayEndAnAdvert(candidates[at])), run.End];

        return silences.Zip(silences.Skip(1), (from, to) => new AdvertStretch(At(from), At(to)));
    }

    private void HeardElsewhere()
    {
        CatalogHeard[] adverts =
        [
            .. catalog
                .Where(heard => heard is { Kind: SegmentKind.Break, Confidence: >= SureOfAdverts })
                .OrderBy(heard => heard.Starts)
                .ThenByDescending(heard => heard.Ends),
        ];
        int[] sounds = [.. Pieces().Select(piece => IsUndecided(piece) && IsOver(adverts, piece) ? Enumerable.Range(0, adverts.Length).MaxBy(sound => Shared(adverts[sound], piece)) : -1)];

        foreach ((int first, int end) in Enumerable.Range(0, adverts.Length).SelectMany(sound => Runs(piece => sounds[piece] == sound)).Where(run => !DoesTheLogoStay(run.First, run.End)))
        {
            Decide(first, end, AdvertRule.HeardElsewhere);
        }
    }

    private void BesideThePods()
    {
        while (IsAnyTakenBeside(TakeAShortOne) || IsAnyTakenBeside(TakeOneInTwoParts) || IsAnyTakenBeside(TakeOneWithoutTheLogo))
        {
        }
    }

    private void BesideThePodsByThePicture()
    {
        foreach ((int first, int end) in Runs(IsInAPod))
        {
            _ = TakeAShortOneByThePicture(end, 1);
            _ = !IsAPreview(first) && TakeAShortOneByThePicture(first, -1);
        }
    }

    private bool IsAnyTakenBeside(Func<int, int, bool> take)
        => Runs(IsInAPod).Any(pod => take(pod.End, 1) || (!IsAPreview(pod.First) && take(pod.First, -1)));

    private void TakeOneAfterAnother(int from, int step)
    {
        int edge = from;
        AdvertRule[] before = [.. rules];

        while (TakeAShortOne(edge, step) || TakeOneInTwoParts(edge, step) || TakeOneWithoutTheLogo(edge, step))
        {
            edge = EndOfWhatWasTaken(edge, step, before);
        }

        _ = TakeAShortOneByThePicture(edge, step);
    }

    private int EndOfWhatWasTaken(int from, int step, AdvertRule[] before)
    {
        int at = from;

        while (at + step >= 0 && at + step <= rules.Length && rules[Math.Min(at, at + step)] != before[Math.Min(at, at + step)])
        {
            at += step;
        }

        return at;
    }

    private bool TakeAShortOne(int from, int step) => TakeTheNext(from, step, IsAnAnnouncement);

    private bool TakeAShortOneByThePicture(int from, int step) => TakeTheNext(from, step, IsAStationAnnouncementByThePicture);

    private bool TakeTheNext(int from, int step, Func<int, int, bool> isShort)
    {
        if (CutsBeyond(from, step).Take(1).ToArray() is not [int to] || !isShort(from, to))
        {
            return false;
        }

        Decide(from, to, AdvertRule.ShortBeside);

        return true;
    }

    private bool IsAnAnnouncement(int one, int other)
        => (Apart(one, other) - StationAnnouncement).Duration() <= ShortTolerance
            || ((Apart(one, other) - Announcement).Duration() <= ShortTolerance && !IsTheProgramme(one, other));

    private bool IsAStationAnnouncementByThePicture(int one, int other)
        => candidates[Math.Min(one, other)].Cut is { } head
            && candidates[Math.Max(one, other)].Cut is { } tail
            && HardChanges(head.Starts - ShortByPictureWithin, head.Ends - SilenceOfItsOwn)
                .SelectMany(_ => HardChanges(tail.Starts + SilenceOfItsOwn, tail.Ends + ShortByPictureWithin), (starts, ends) => ends - starts)
                .Any(length => (length - StationAnnouncement).Duration() <= ShortByPictureWithin)
            && IsTheLogoGone(one, other, LeastGoneFromABreak);

    private IEnumerable<TimeSpan> HardChanges(TimeSpan from, TimeSpan to) => hardChanges.Where(change => change >= from && change <= to);

    private bool TakeOneInTwoParts(int from, int step)
    {
        if (CutsBeyond(from, step).Take(2).ToArray() is not [int inner, int to] || !IsOneInTwoParts(from, inner, to) || AreTwoPartsTheProgramme(from, inner, to))
        {
            return false;
        }

        Decide(from, to, AdvertRule.InTwoParts);

        return true;
    }

    private bool IsOneInTwoParts(int from, int inner, int to)
        => (Apart(from, to) - SegmentGrid.Step).Duration() <= AdvertsByLength.AloneOffTheGrid
            && ((Apart(from, inner) - ShortPart).Duration() <= ShortTolerance || (Apart(inner, to) - ShortPart).Duration() <= ShortTolerance);

    private bool AreTwoPartsTheProgramme(int from, int inner, int to)
        => AdvertsByLength.IsBetweenAPreviewsSilences(candidates[Math.Min(from, to)], candidates[Math.Max(from, to)])
            || HasATheme(from, to)
            || IsTheProgramme(from, to)
            || DoesTheLogoStayInTheLongPart(from, inner, to);

    private bool DoesTheLogoStayInTheLongPart(int from, int inner, int to)
        => Apart(from, inner) > Apart(inner, to) ? DoesTheLogoStay(from, inner) : DoesTheLogoStay(inner, to);

    private bool TakeOneWithoutTheLogo(int from, int step)
    {
        int to = CutsBeyond(from, step)
            .TakeWhile(cut => Apart(from, cut) <= longestWithoutTheLogo)
            .FirstOrDefault(cut => SegmentGrid.IsAMultiple(Apart(from, cut), Apart(from, cut), AdvertsByLength.Tolerance) && IsTheLogoGone(from, cut), from);

        if (to == from || HasATheme(from, to) || IsTheProgramme(from, to))
        {
            return false;
        }

        Decide(from, to, AdvertRule.WithoutTheLogo);

        return true;
    }

    private void BreaksWithoutTheLogo()
    {
        int[] silences = [.. Enumerable.Range(starts + 1, candidates.Count - starts - 2).Where(at => AdvertsByLength.MayEndAnAdvert(candidates[at]))];
        int[] edges = [starts, .. silences, candidates.Count - 1];
        bool[] gone = [.. edges.Zip(edges.Skip(1), IsWithoutTheLogo)];
        bool[] without = [.. gone.Select((part, at) => part || (AreBothBeside(gone, at) && Apart(edges[at], edges[at + 1]) <= AdvertsByLength.SliverWithin))];

        foreach ((int first, int end) in BoundaryCandidates.Runs(without).Where(run => run.From > 0 && run.To < without.Length))
        {
            TakeABreak(edges[first], edges[end]);
        }
    }

    private static bool AreBothBeside(bool[] parts, int at) => at > 0 && at < parts.Length - 1 && parts[at - 1] && parts[at + 1];

    private bool IsWithoutTheLogo(int from, int to)
        => Enumerable.Range(from, to - from).All(IsInAPod)
            || (IsTheLogoGone(from, to, LeastGoneFromAPartOfABreak) && !DoesTheLogoStayForLong(from, to) && !HasATheme(from, to) && !IsTheProgramme(from, to));

    private void TakeABreak(int from, int to)
    {
        if (IsAsLongAsABreak(candidates[from].Cut!, candidates[to].Cut!) && Undecided(from, to) >= LeastUndecidedInABreak && IsTheLogoGone(from, to, LeastGoneFromABreak))
        {
            Decide(from, to, AdvertRule.BreakWithoutTheLogo);
        }
    }

    private static bool IsAsLongAsABreak(AdvertCut head, AdvertCut tail) => IsAsLongAsABreak(tail.At - head.At) || IsAsLongAsABreak(tail.Ends - head.Ends);

    private static bool IsAsLongAsABreak(TimeSpan length) => length <= LongestBreak && SegmentGrid.Off(length) <= AdvertsByLength.Tolerance;

    private TimeSpan Undecided(int from, int to)
        => Enumerable.Range(from, to - from).Where(IsUndecided).Aggregate(TimeSpan.Zero, (total, piece) => total + Apart(piece, piece + 1));

    private IEnumerable<int> CutsBeyond(int from, int step)
    {
        for (int at = from + step; at >= 0 && at < candidates.Count && IsUndecided(Math.Min(at, at - step)); at += step)
        {
            if (AdvertsByLength.MayEndAnAdvert(candidates[at]))
            {
                yield return at;
            }
        }
    }

    private void CutByTheEdge()
    {
        int first = Array.FindIndex(Pieces(), piece => !IsUndecided(piece));
        int last = Array.FindLastIndex(Pieces(), piece => !IsUndecided(piece));

        if (first < 0)
        {
            return;
        }

        if (IsInAPod(first) && !IsAPreview(first) && At(first) - candidates[0].At <= LongestCutByTheEdge)
        {
            DecideAtTheEdge(0, first);
        }

        if (IsInAPod(last) && candidates[^1].At - At(last + 1) <= LongestCutByTheEdge)
        {
            DecideAtTheEdge(last + 1, rules.Length);
        }
    }

    private void DecideAtTheEdge(int first, int end)
    {
        if (!HasATheme(first, end) && !IsTheProgramme(first, end))
        {
            Decide(first, end, AdvertRule.CutByTheEdge);
        }
    }

    private bool MayBeALongAdvert(int from, int to) => IsTheLogoGone(from, to) && !HasATheme(from, to) && !IsTheProgramme(from, to);

    private void SoldByPhone(IReadOnlyList<PiecesToHear> longOnes, SegmentContext context)
    {
        PiecesToHear[] sold = [.. longOnes.Where(pieces => AdvertSayings.SellByPhone(context.TextAt(pieces.Place)))];

        DecideByTheWords(sold, AdvertRule.SellsByPhone);

        foreach (PiecesToHear pieces in sold)
        {
            TakeOneAfterAnother(pieces.End, 1);
            TakeOneAfterAnother(pieces.First, -1);
        }
    }

    private void ByTheSponsorLetters(IReadOnlyList<PiecesToSee> screens, SegmentContext context)
    {
        foreach (PiecesToSee pieces in screens.Where(pieces => context.ShowsSponsorsAt(pieces.Place)))
        {
            Array.Fill(rules, AdvertRule.ShowsItsSponsors, pieces.First, pieces.End - pieces.First);
        }
    }

    private void ByTheWords(IReadOnlyList<PiecesToHear> around, SegmentContext context)
    {
        if (context.Heard.Count is 0)
        {
            return;
        }

        ProgrammeNames names = ProgrammeNames.Of(context.ProgrammeName, context.NextProgrammeName, context.CommonPairs);

        DecideByTheWords(around.Where(pieces => pieces.Place.Reason is PlaceToHearReason.InAdverts or PlaceToHearReason.InAdvertsAtTheStart && AdvertSayings.ThankTheSponsors(context.TextAt(pieces.Place))), AdvertRule.ThanksItsSponsors);
        DecideByTheWords(around.Where(pieces => pieces.Place.Reason is PlaceToHearReason.InAdverts && names.AnnounceTheNextEpisode(context.TextAt(pieces.Place))), AdvertRule.AnnouncesTheNextEpisode);
        DecideByTheWords(around.Where(pieces => pieces.Place.Reason is PlaceToHearReason.BesideAdverts && IsBesideAdverts(pieces) && names.NameTheNextProgramme(context.TextAt(pieces.Place))), AdvertRule.NamesTheNextProgramme);
    }

    private void DecideByTheWords(IEnumerable<PiecesToHear> told, AdvertRule rule)
    {
        foreach (PiecesToHear pieces in told.ToArray())
        {
            Array.Fill(rules, rule, pieces.First, pieces.End - pieces.First);
        }
    }

    private bool IsBesideAdverts(PiecesToHear pieces)
        => (pieces.First > starts && IsSkipped(pieces.First - 1)) || (pieces.End < rules.Length && IsSkipped(pieces.End));

    private bool IsSkipped(int piece) => rules[piece] is not AdvertRule.None && !IsAnnouncedByTheProgramme(piece);

    private bool IsAnnouncedByTheProgramme(int piece) => rules[piece] is AdvertRule.AnnouncesTheNextEpisode or AdvertRule.ThanksItsSponsors or AdvertRule.ShowsItsSponsors;

    private bool IsTheLogoGone(int one, int other, double share = LogoSeconds.GoneShare) => Logo?.IsGone(At(Math.Min(one, other)), At(Math.Max(one, other)), share) is true;

    private bool DoesTheLogoStay(int one, int other) => Logo?.StaysAsUsual(At(Math.Min(one, other)), At(Math.Max(one, other))) is true;

    private bool DoesTheLogoStayForLong(int from, int to) => Logo?.StaysAsUsualForLong(At(from), At(to)) is true;

    private bool IsTheProgramme(int one, int other)
        => IsTheProgramme(At(Math.Min(one, other)), At(Math.Max(one, other)))
            || BetweenItsSilences((Math.Min(one, other), Math.Max(one, other))).Any(part => SponsorPictures.Fill(evidence, part.Starts, part.Ends) || AreTenStillSeconds(part));

    private bool IsTheProgramme(TimeSpan from, TimeSpan to) => Logo?.StaysAsUsual(from, to) is true || SponsorPictures.Fill(evidence, from, to);

    private bool IsTheLogoDrawn(TimeSpan from, TimeSpan to) => Logo?.IsDrawnThrough(from, to) is true;

    private bool AreTenStillSeconds(AdvertStretch part)
        => (part.Ends - part.Starts - Announcement).Duration() <= AdvertsByLength.Tolerance && SponsorPictures.StandStill(evidence, part.Starts, part.Ends);

    private bool HasATheme(int one, int other)
    {
        CatalogHeard[] themes = [.. catalog.Where(heard => heard is { Kind: SegmentKind.Opening or SegmentKind.Ending } && InAdverts(heard) <= MostOfAThemeInAdverts)];

        return Enumerable.Range(Math.Min(one, other), Math.Abs(one - other)).Any(piece => IsOver(themes, piece));
    }

    private TimeSpan InAdverts(CatalogHeard heard)
        => Pieces()
            .Where(piece => rules[piece] is not (AdvertRule.None or AdvertRule.BeforeTheProgramme) && At(piece) < heard.Ends && At(piece + 1) > heard.Starts)
            .Where(piece => !IsInTheSilence(piece + 1, heard.Starts) && !IsInTheSilence(piece, heard.Ends))
            .Aggregate(TimeSpan.Zero, (total, piece) => total + Shared(heard, piece));

    private bool IsInTheSilence(int candidate, TimeSpan at) => candidates[candidate].Cut is { } cut && ThemesByLength.IsIn(at, cut);

    private TimeSpan Shared(CatalogHeard heard, int piece) => Earlier(At(piece + 1), heard.Ends) - Later(At(piece), heard.Starts);

    private bool IsOver(IReadOnlyList<CatalogHeard> heard, int piece) => CatalogFix.Over(heard, candidates[piece].At, candidates[piece + 1].At) is not null;

    private void Decide(int one, int other, AdvertRule rule)
    {
        for (int piece = Math.Min(one, other); piece < Math.Max(one, other); piece++)
        {
            rules[piece] = IsUndecided(piece) ? rule : rules[piece];
        }
    }

    private IReadOnlyList<(int First, int End)> Runs(Func<int, bool> takes) => [.. BoundaryCandidates.Runs([.. Enumerable.Range(0, Math.Max(0, candidates.Count - 1)).Select(takes)])];

    private int[] Pieces() => [.. Enumerable.Range(0, rules.Length)];

    private bool IsUndecided(int piece) => rules[piece] is AdvertRule.None && !IsAPreview(piece);

    private bool IsAPreview(int piece) => piece >= starts && ByLength.IsAPreview(piece);

    private bool IsInAPod(int piece) => piece >= starts && !IsUndecided(piece);

    private AdvertStretch[] StretchesOf(Func<int, bool> takes)
        => [.. Runs(takes).Select(run => new AdvertStretch(candidates[run.First].At, candidates[run.End].At))];

    private static TimeSpan Earlier(TimeSpan one, TimeSpan other) => one < other ? one : other;

    private static TimeSpan Later(TimeSpan one, TimeSpan other) => one > other ? one : other;

    private TimeSpan Apart(int one, int other) => (At(one) - At(other)).Duration();

    private TimeSpan At(int candidate) => candidates[candidate].Cut?.At ?? candidates[candidate].At;
}

namespace Carina.Domain.Segments;

public enum SongEdgeCue
{
    Logo = 1,

    Silence = 2,

    Adverts = 3,

    Caption = 4,
}

public sealed record SongEdge(TimeSpan At, SongEdgeCue Cue);

public sealed class SongEdges
{
    public const double LeastGone = 0.6;

    public const int SecondsOfTheLogo = 4;

    public const int FewestSecondsShown = 3;

    public const int MostSecondsShownOnceGone = 1;

    public const int FewestSecondsShownAtTheStart = 2;

    public const int SecondsTheLogoStays = 7;

    public const int FewestSecondsShownAsItStays = 6;

    public const int MostSecondsLostAsItReturns = 3;

    public const byte ChangeAsTheLogoReturns = 50;

    public const byte ChangeAsTheLogoLeaves = 35;

    public const byte ChangeInASilence = SponsorPictures.HardChange;

    public static readonly TimeSpan BeforeTheLogoReturns = TimeSpan.FromSeconds(1.6);

    public static readonly TimeSpan LogoStaysGoneFor = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan LastChangeBeforeTheLogoStays = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan LogoReturnsWithin = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan LogoLookedForWithin = TimeSpan.FromSeconds(6);

    public static readonly TimeSpan ShortestSilenceAtTheEnd = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan SilenceBeforeTheEnd = TimeSpan.FromSeconds(0.2);

    public static readonly TimeSpan SilenceAfterTheEnd = TimeSpan.FromSeconds(4);

    public static readonly TimeSpan AdvertsAfterTheEnd = TimeSpan.FromSeconds(1.5);

    public static readonly TimeSpan JoinedWithin = TimeSpan.FromSeconds(4);

    public static readonly TimeSpan OneEdgeWithin = TimeSpan.FromSeconds(0.6);

    public static readonly TimeSpan ShortestSilenceAtTheStart = TimeSpan.FromSeconds(0.8);

    public static readonly TimeSpan SilenceAfterTheStart = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan BesideTheLine = TimeSpan.FromSeconds(0.3);

    public static readonly TimeSpan BesideAFrame = TimeSpan.FromSeconds(0.1);

    public static readonly TimeSpan VoiceAfterItsWords = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan VoiceBeforeItsWords = TimeSpan.FromSeconds(1.5);

    private readonly SegmentEvidence evidence;

    private readonly LogoSeconds logo;

    private readonly bool[] shown;

    private readonly IReadOnlyList<PlacedFrame> changes;

    private readonly IReadOnlyList<AdvertCut> silences;

    private readonly IReadOnlyList<AdvertStretch> adverts;

    private readonly TimeSpan length;

    public SongEdges(SegmentEvidence evidence, LogoSeconds logo, ThemeSurroundings around)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(logo);
        ArgumentNullException.ThrowIfNull(around);

        this.evidence = evidence;
        this.logo = logo;
        shown = logo.Shown;
        changes = evidence.Changes(ChangeInASilence);
        silences = around.Cuts;
        adverts = around.Stretches;
        length = evidence.Length;
    }

    public static TimeSpan UnspokenFrom(TimeSpan starts, TimeSpan? wordsBefore) => wordsBefore > starts - BesideTheLine ? wordsBefore.Value : starts - BesideTheLine;

    public SongEdge? EndOf(TimeSpan starts, TimeSpan ends, TimeSpan? wordsAfter, TimeSpan? songAfter)
    {
        LogoReturn? back = ReturnOfTheLogo(starts, ends);
        TimeSpan words = wordsAfter ?? length;
        TimeSpan returns = back?.Ends ?? back?.At ?? length;
        FoundEdge[] found =
        [
            .. new[] { AtTheReturn(back), AtASilence(ends, returns), AtAdverts(ends, returns) }
                .OfType<FoundEdge>()
                .Where(edge => edge.At <= words),
        ];

        if (songAfter is { } next && next - ends <= JoinedWithin && next <= returns && found.All(edge => next <= edge.From))
        {
            return null;
        }

        if (found.Length is 0)
        {
            return BeforeTheWords(new FoundEdge(back?.At - BeforeTheLogoReturns is { } last && last < ends ? last : ends, SongEdgeCue.Caption, ends), wordsAfter);
        }

        TimeSpan first = found.Min(edge => edge.At);
        FoundEdge taken = found.Where(edge => edge.At - first < OneEdgeWithin).MinBy(edge => edge.Cue)!;

        return BeforeTheWords(BeforeTheNextSound(taken, starts, ends), wordsAfter);
    }

    public TimeSpan UnspokenUntil(TimeSpan starts, TimeSpan ends, TimeSpan? wordsAfter)
    {
        TimeSpan until = DyingSound.Until(evidence, starts, ends);

        return wordsAfter < until ? wordsAfter.Value : until;
    }

    public SongEdge? StartOf(TimeSpan starts, TimeSpan ends, TimeSpan? wordsBefore)
    {
        if (GoneFrom(starts, ends) is not { } gone)
        {
            return null;
        }

        TimeSpan earliest = UnspokenFrom(starts, wordsBefore);
        SongEdge? left = gone > starts ? AsTheLogoLeaves(starts, gone, earliest) : AsTheLogoLeftBefore(starts, earliest);

        if (left?.At > starts + BesideTheLine)
        {
            return AfterTheWords(left, wordsBefore);
        }

        SongEdge[] found =
        [
            .. new[] { left }.OfType<SongEdge>(),
            .. silences
                .Where(silence => silence.Length >= ShortestSilenceAtTheStart && silence.Ends >= earliest && silence.At >= wordsBefore.GetValueOrDefault() && silence.At <= starts + SilenceAfterTheStart)
                .Select(silence => new SongEdge(CutIn(silence) ?? silence.At, SongEdgeCue.Silence)),
            .. adverts
                .Where(advert => advert.Ends >= earliest && advert.Ends <= starts + BesideTheLine)
                .Select(advert => new SongEdge(advert.Ends, SongEdgeCue.Adverts)),
        ];

        if (found.Length is 0)
        {
            return new SongEdge(starts + VoiceAfterItsWords, SongEdgeCue.Caption);
        }

        TimeSpan last = found.Max(edge => edge.At);

        return AfterTheWords(found.Where(edge => last - edge.At < OneEdgeWithin).OrderBy(edge => edge.Cue).ThenByDescending(edge => edge.At).First(), wordsBefore);
    }

    private static SongEdge BeforeTheWords(FoundEdge edge, TimeSpan? words)
    {
        TimeSpan? voice = words - VoiceBeforeItsWords;
        bool startsAfterTheEdge = edge.Cue is SongEdgeCue.Adverts || (edge.Cue is SongEdgeCue.Silence && edge.From <= voice);

        return new SongEdge(voice < edge.At && !startsAfterTheEdge ? voice.Value : edge.At, edge.Cue);
    }

    private static SongEdge AfterTheWords(SongEdge edge, TimeSpan? words)
        => edge.Cue is SongEdgeCue.Logo && words + VoiceAfterItsWords is { } silent && silent > edge.At ? edge with { At = silent } : edge;

    private static FoundEdge? AtTheReturn(LogoReturn? back) => back?.Ends is { } ends ? new FoundEdge(ends, SongEdgeCue.Logo, ends) : null;

    private FoundEdge BeforeTheNextSound(FoundEdge edge, TimeSpan starts, TimeSpan ends)
    {
        TimeSpan until = DyingSound.Until(evidence, starts, ends);
        TimeSpan last = until - BesideTheLine > ends ? until - BesideTheLine : ends;

        return edge.At <= last || (edge.Cue is SongEdgeCue.Adverts && edge.At <= until) ? edge : edge with { At = last };
    }

    private FoundEdge? AtASilence(TimeSpan ends, TimeSpan returns)
        => silences.FirstOrDefault(silence => silence.Length >= ShortestSilenceAtTheEnd
                                              && silence.At >= ends - SilenceBeforeTheEnd
                                              && silence.At <= returns + BesideTheLine
                                              && silence.Starts <= ends + SilenceAfterTheEnd) is { } found
            ? new FoundEdge(CutIn(found) ?? found.At, SongEdgeCue.Silence, found.Starts)
            : null;

    private FoundEdge? AtAdverts(TimeSpan ends, TimeSpan returns)
        => adverts
            .Select(advert => advert.Starts)
            .Where(at => at >= ends - BesideTheLine && at <= ends + AdvertsAfterTheEnd && at <= returns + BesideTheLine)
            .Select(at => new FoundEdge(at, SongEdgeCue.Adverts, at))
            .FirstOrDefault();

    private TimeSpan? GoneFrom(TimeSpan starts, TimeSpan ends)
    {
        int around = (int)starts.TotalSeconds;
        bool isStillShown = Shown(around - 1, 3) >= FewestSecondsShownAtTheStart;
        int last = (int)(ends - LogoStaysGoneFor).TotalSeconds;
        TimeSpan? gone = isStillShown
            ? Enumerable.Range(around, Math.Max(0, last - around + 1)).Where(HasTheLogoGone).Select(second => (TimeSpan?)TimeSpan.FromSeconds(second)).FirstOrDefault()
            : starts;

        return gone is { } from && logo.IsGone(from, ends, LeastGone) ? from : null;
    }

    private LogoReturn? ReturnOfTheLogo(TimeSpan starts, TimeSpan ends)
        => GoneFrom(starts, ends) is { } gone ? ReturnInTheLine(gone, ends) ?? ReturnAfterTheLine(ends) : null;

    private LogoReturn? ReturnInTheLine(TimeSpan gone, TimeSpan ends)
    {
        int first = (int)gone.TotalSeconds;
        int stays = Enumerable.Range(first, Math.Max(0, (int)ends.TotalSeconds - first + 1)).FirstOrDefault(second => IsTheLogoBack(first, second), -1);

        if (stays < 0)
        {
            return null;
        }

        TimeSpan at = TimeSpan.FromSeconds(FirstShownBefore(stays));

        return new LogoReturn(at, CutBefore(at) ?? LastCutBefore(at) ?? at - BeforeTheLogoReturns);
    }

    private LogoReturn? ReturnAfterTheLine(TimeSpan ends)
    {
        int first = (int)ends.TotalSeconds;
        int end = (int)(ends + LogoLookedForWithin).TotalSeconds;

        return Enumerable.Range(first, end - first)
            .Where(DoesTheLogoReturn)
            .Select(second => TimeSpan.FromSeconds(second))
            .Select(at => new LogoReturn(at, CutBefore(at) is { } cut && cut <= ends + LogoReturnsWithin ? cut : null))
            .FirstOrDefault();
    }

    private int FirstShownBefore(int second)
    {
        int first = second;

        while (Enumerable.Range(first - MostSecondsLostAsItReturns - 1, MostSecondsLostAsItReturns + 1).Any(before => before >= 0 && shown[before]))
        {
            first = Array.LastIndexOf(shown, true, first - 1);
        }

        return first;
    }

    private SongEdge? AsTheLogoLeftBefore(TimeSpan starts, TimeSpan earliest)
    {
        int first = Math.Max(1, (int)(starts - BesideTheLine).TotalSeconds - 1);
        int last = Enumerable.Range(first, (int)starts.TotalSeconds - first + 1).FirstOrDefault(DoesTheLogoLeave, -1);

        return last < 0 ? null : AsTheLogoLeaves(starts, TimeSpan.FromSeconds(last + 1), earliest);
    }

    private SongEdge? AsTheLogoLeaves(TimeSpan starts, TimeSpan gone, TimeSpan earliest)
    {
        if (CutIn(gone - TimeSpan.FromSeconds(1), gone + BesideAFrame, ChangeAsTheLogoLeaves) is { } cut)
        {
            return cut >= earliest ? new SongEdge(cut, SongEdgeCue.Logo) : null;
        }

        return gone > starts ? new SongEdge(gone + TimeSpan.FromSeconds(1), SongEdgeCue.Logo) : null;
    }

    private bool HasTheLogoGone(int second) => second + SecondsOfTheLogo <= shown.Length && Shown(second, SecondsOfTheLogo) is 0;

    private bool IsTheLogoBack(int gone, int second)
        => DoesTheLogoStay(second)
           || DoesTheLogoStayUntilAdverts(second)
           || (second >= gone + LogoStaysGoneFor.TotalSeconds && DoesTheLogoReturn(second) && CutBefore(TimeSpan.FromSeconds(second)) is not null);

    private bool DoesTheLogoStayUntilAdverts(int second)
    {
        int left = adverts.Select(advert => (int)advert.Starts.TotalSeconds - second).Where(seconds => seconds > 0).DefaultIfEmpty(int.MaxValue).Min();

        return second > 0
               && second < shown.Length
               && left is >= FewestSecondsShown and < SecondsTheLogoStays
               && !shown[second - 1]
               && shown[second]
               && Shown(second, left) >= Math.Max(FewestSecondsShown, left - 1);
    }

    private bool DoesTheLogoStay(int second)
        => second > 0 && second + SecondsTheLogoStays <= shown.Length && !shown[second - 1] && shown[second] && Shown(second, SecondsTheLogoStays) >= FewestSecondsShownAsItStays;

    private bool DoesTheLogoReturn(int second)
        => second > 0 && second + SecondsOfTheLogo <= shown.Length && !shown[second - 1] && shown[second] && Shown(second, SecondsOfTheLogo) >= FewestSecondsShown;

    private bool DoesTheLogoLeave(int second)
        => second + 1 + SecondsOfTheLogo <= shown.Length
            && shown[second]
            && !shown[second + 1]
            && Shown(second + 1, SecondsOfTheLogo) <= MostSecondsShownOnceGone
            && Shown(second + 1 - SecondsOfTheLogo, SecondsOfTheLogo) >= FewestSecondsShown;

    private int Shown(int first, int seconds) => Enumerable.Range(first, seconds).Count(second => second >= 0 && second < shown.Length && shown[second]);

    private TimeSpan? CutBefore(TimeSpan theLogo) => CutIn(theLogo - BeforeTheLogoReturns, theLogo + BesideAFrame, ChangeAsTheLogoReturns);

    private TimeSpan? LastCutBefore(TimeSpan theLogo)
        => changes
            .Where(change => change.At >= theLogo - LastChangeBeforeTheLogoStays && change.At <= theLogo && change.Light.Change >= ChangeAsTheLogoReturns)
            .Select(change => (TimeSpan?)change.At)
            .LastOrDefault();

    private TimeSpan? CutIn(AdvertCut silence) => CutIn(silence.Starts - BesideAFrame, silence.Ends + BesideAFrame, ChangeInASilence);

    private TimeSpan? CutIn(TimeSpan from, TimeSpan to, byte least)
        => changes
            .Where(change => change.At >= from && change.At <= to && change.Light.Change >= least)
            .OrderByDescending(change => change.Light.Change)
            .Select(change => (TimeSpan?)change.At)
            .FirstOrDefault();

    private sealed record LogoReturn(TimeSpan At, TimeSpan? Ends);

    private sealed record FoundEdge(TimeSpan At, SongEdgeCue Cue, TimeSpan From);
}

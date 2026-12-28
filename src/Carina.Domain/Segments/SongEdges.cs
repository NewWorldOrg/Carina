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

    public const byte ChangeAsTheLogoReturns = 50;

    public const byte ChangeAsTheLogoLeaves = 35;

    public const byte ChangeInASilence = SponsorPictures.HardChange;

    public static readonly TimeSpan BeforeTheLogoReturns = TimeSpan.FromSeconds(1.6);

    public static readonly TimeSpan LogoStaysGoneFor = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan LogoReturnsWithin = TimeSpan.FromSeconds(3);

    public static readonly TimeSpan LogoLookedForWithin = TimeSpan.FromSeconds(6);

    public static readonly TimeSpan ShortestSilenceAtTheEnd = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan SilenceBeforeTheEnd = TimeSpan.FromSeconds(0.2);

    public static readonly TimeSpan SilenceAfterTheEnd = TimeSpan.FromSeconds(4);

    public static readonly TimeSpan AdvertsAfterTheEnd = TimeSpan.FromSeconds(1.5);

    public static readonly TimeSpan JoinedWithin = TimeSpan.FromSeconds(4);

    public static readonly TimeSpan OneEdgeWithin = TimeSpan.FromSeconds(0.6);

    public static readonly TimeSpan BeforeTheStart = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan ShortestSilenceAtTheStart = TimeSpan.FromSeconds(0.8);

    public static readonly TimeSpan SilenceAfterTheStart = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan BesideTheLine = TimeSpan.FromSeconds(0.3);

    public static readonly TimeSpan BesideAFrame = TimeSpan.FromSeconds(0.1);

    public static readonly TimeSpan VoiceAfterItsWords = TimeSpan.FromSeconds(0.5);

    public static readonly TimeSpan VoiceBeforeItsWords = TimeSpan.FromSeconds(1.5);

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

        this.logo = logo;
        shown = logo.Shown;
        changes = evidence.Changes(ChangeInASilence);
        silences = around.Cuts;
        adverts = around.Stretches;
        length = evidence.Length;
    }

    public SongEdge? EndOf(TimeSpan starts, TimeSpan ends, TimeSpan? wordsAfter, TimeSpan? songAfter)
    {
        LogoReturn? back = ReturnOfTheLogo(starts, ends);
        TimeSpan words = wordsAfter ?? length;
        TimeSpan returns = back?.Cut ?? back?.At ?? length;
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
            return BeforeTheWords(new SongEdge(ends, SongEdgeCue.Caption), wordsAfter);
        }

        TimeSpan first = found.Min(edge => edge.At);
        FoundEdge taken = found.Where(edge => edge.At - first < OneEdgeWithin).MinBy(edge => edge.Cue)!;

        return BeforeTheWords(new SongEdge(taken.At, taken.Cue), wordsAfter);
    }

    public SongEdge StartOf(TimeSpan starts, TimeSpan ends, TimeSpan? wordsBefore)
    {
        TimeSpan earliest = starts - BeforeTheStart > wordsBefore.GetValueOrDefault() ? starts - BeforeTheStart : wordsBefore.GetValueOrDefault();
        SongEdge? left = AsTheLogoLeaves(starts, ends, earliest);

        if (left?.At > starts + BesideTheLine)
        {
            return AfterTheWords(left, wordsBefore);
        }

        SongEdge[] found =
        [
            .. new[] { left }.OfType<SongEdge>(),
            .. silences
                .Where(silence => silence.Length >= ShortestSilenceAtTheStart && silence.At >= earliest && silence.At <= starts + SilenceAfterTheStart)
                .Select(silence => new SongEdge(CutIn(silence) ?? silence.At, SongEdgeCue.Silence)),
            .. adverts
                .Where(advert => advert.Ends >= earliest && advert.Ends <= starts + BesideTheLine)
                .Select(advert => new SongEdge(advert.Ends, SongEdgeCue.Adverts)),
        ];

        if (found.Length is 0)
        {
            return new SongEdge(starts - wordsBefore < VoiceAfterItsWords ? starts + VoiceAfterItsWords : starts, SongEdgeCue.Caption);
        }

        TimeSpan last = found.Max(edge => edge.At);

        return AfterTheWords(found.Where(edge => last - edge.At < OneEdgeWithin).OrderBy(edge => edge.Cue).ThenByDescending(edge => edge.At).First(), wordsBefore);
    }

    private static SongEdge BeforeTheWords(SongEdge edge, TimeSpan? words)
        => edge.Cue is SongEdgeCue.Logo or SongEdgeCue.Caption && words - VoiceBeforeItsWords is { } voice && voice < edge.At ? edge with { At = voice } : edge;

    private static SongEdge AfterTheWords(SongEdge edge, TimeSpan? words)
        => edge.Cue is SongEdgeCue.Logo && words + VoiceAfterItsWords is { } silent && silent > edge.At ? edge with { At = silent } : edge;

    private static FoundEdge? AtTheReturn(LogoReturn? back) => back?.Cut is { } cut ? new FoundEdge(cut, SongEdgeCue.Logo, cut) : null;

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

    private LogoReturn? ReturnOfTheLogo(TimeSpan starts, TimeSpan ends)
    {
        if (!logo.IsGone(starts, ends, LeastGone))
        {
            return null;
        }

        int first = (int)Math.Ceiling((starts + LogoStaysGoneFor).TotalSeconds);
        int end = (int)(ends + LogoLookedForWithin).TotalSeconds;

        return Enumerable.Range(first, Math.Max(0, end - first))
            .Where(DoesTheLogoReturn)
            .Select(second => TimeSpan.FromSeconds(second))
            .Select(at => new LogoReturn(at, CutIn(at - BeforeTheLogoReturns, at + BesideAFrame, ChangeAsTheLogoReturns) is { } cut && cut > starts + LogoStaysGoneFor && cut <= ends + LogoReturnsWithin ? cut : null))
            .FirstOrDefault(back => back.Cut is not null || back.At > ends);
    }

    private SongEdge? AsTheLogoLeaves(TimeSpan starts, TimeSpan ends, TimeSpan earliest)
    {
        int around = (int)starts.TotalSeconds;
        bool isStillShown = Shown(around - 1, 3) >= FewestSecondsShownAtTheStart;
        int first = Math.Max(1, (int)(starts - BeforeTheStart).TotalSeconds - 1);
        int end = (int)(ends - LogoStaysGoneFor).TotalSeconds;
        int last = Enumerable.Range(first, Math.Max(0, end - first))
            .TakeWhile(second => isStillShown || TimeSpan.FromSeconds(second) <= starts)
            .FirstOrDefault(DoesTheLogoLeave, -1);

        if (last < 0)
        {
            return null;
        }

        TimeSpan gone = TimeSpan.FromSeconds(last + 1);

        if (CutIn(TimeSpan.FromSeconds(last), gone + BesideAFrame, ChangeAsTheLogoLeaves) is { } cut)
        {
            return cut >= earliest ? new SongEdge(cut, SongEdgeCue.Logo) : null;
        }

        return gone > starts ? new SongEdge(gone + TimeSpan.FromSeconds(1), SongEdgeCue.Logo) : null;
    }

    private bool DoesTheLogoReturn(int second)
        => second > 0 && second + SecondsOfTheLogo <= shown.Length && !shown[second - 1] && shown[second] && Shown(second, SecondsOfTheLogo) >= FewestSecondsShown;

    private bool DoesTheLogoLeave(int second)
        => second + 1 + SecondsOfTheLogo <= shown.Length
            && shown[second]
            && !shown[second + 1]
            && Shown(second + 1, SecondsOfTheLogo) <= MostSecondsShownOnceGone
            && Shown(second + 1 - SecondsOfTheLogo, SecondsOfTheLogo) >= FewestSecondsShown;

    private int Shown(int first, int seconds) => Enumerable.Range(first, seconds).Count(second => second >= 0 && second < shown.Length && shown[second]);

    private TimeSpan? CutIn(AdvertCut silence) => CutIn(silence.Starts - BesideAFrame, silence.Ends + BesideAFrame, ChangeInASilence);

    private TimeSpan? CutIn(TimeSpan from, TimeSpan to, byte least)
        => changes
            .Where(change => change.At >= from && change.At <= to && change.Light.Change >= least)
            .OrderByDescending(change => change.Light.Change)
            .Select(change => (TimeSpan?)change.At)
            .FirstOrDefault();

    private sealed record LogoReturn(TimeSpan At, TimeSpan? Cut);

    private sealed record FoundEdge(TimeSpan At, SongEdgeCue Cue, TimeSpan From);
}

namespace Carina.Domain.Segments;

public sealed record ProgrammeSpan(TimeSpan Starts, TimeSpan Ends)
{
    public const double FilmsWithinItsPart = 1d / 3;

    public static readonly TimeSpan FilmsWithinAtMost = TimeSpan.FromMinutes(20);

    public static TimeSpan OutsideTheGuide => CatalogKinds.EdgeWithin;

    public static TimeSpan ThemesWithin => CatalogKinds.ThemeEdgeWithin;

    public TimeSpan Length => Ends - Starts;

    public bool IsShort => Length < ThemesWithin + OutsideTheGuide;

    public TimeSpan FilmsWithin
        => TimeSpan.FromTicks(Math.Min(Math.Clamp((Length * FilmsWithinItsPart).Ticks, ThemesWithin.Ticks, FilmsWithinAtMost.Ticks), (Length - OutsideTheGuide).Ticks));

    public static ProgrammeSpan Of(ProgrammeCopy programme, TimeSpan length)
    {
        ArgumentNullException.ThrowIfNull(programme);

        return new ProgrammeSpan(programme.ProgrammeStartsAt - programme.RecordingStartedAt, programme.ProgrammeEndsAt - programme.RecordingStartedAt ?? length);
    }

    public SegmentKind? ThemeAt(TimeSpan starts, TimeSpan ends, TimeSpan within)
        => starts + ends < Starts + Ends ? OpeningAt(starts, within) : EndingAt(ends, within);

    public (TimeSpan From, TimeSpan To) PartFor(SegmentKind kind, TimeSpan longest)
        => kind is SegmentKind.Opening
            ? (Starts - OutsideTheGuide, Starts + FilmsWithin + longest)
            : (Ends - FilmsWithin - longest, Ends + OutsideTheGuide);

    public (TimeSpan From, TimeSpan To) ThemesLieIn(SegmentKind kind)
        => kind is SegmentKind.Opening
            ? (Starts + OutsideTheGuide, Starts + FilmsWithin)
            : (Ends - FilmsWithin, Ends - OutsideTheGuide);

    private SegmentKind? OpeningAt(TimeSpan starts, TimeSpan within)
        => starts >= Starts - OutsideTheGuide && starts <= Starts + within ? SegmentKind.Opening : null;

    private SegmentKind? EndingAt(TimeSpan ends, TimeSpan within)
        => ends >= Ends - within && ends <= Ends + OutsideTheGuide ? SegmentKind.Ending : null;
}

namespace Carina.Domain.Segments;

public sealed record CatalogHeard
{
    public CatalogHeard(
        TimeSpan starts,
        TimeSpan ends,
        SegmentKind? kind,
        double? confidence = null)
    {
        if (starts < TimeSpan.Zero || ends <= starts)
        {
            throw new ArgumentException("A stretch starts no earlier than its recording's own zero and ends after it starts.", nameof(ends));
        }

        if (kind is SegmentKind given && !Enum.IsDefined(given))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A stretch counts as one of the kinds of segment.");
        }

        if (confidence is double sure && !(sure is >= 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "A confidence lies from 0 to 1.");
        }

        Starts = starts;
        Ends = ends;
        Kind = kind;
        Confidence = confidence;
    }

    public TimeSpan Starts { get; }

    public TimeSpan Ends { get; }

    public SegmentKind? Kind { get; }

    public double? Confidence { get; }

    public static CatalogHeard Of(CatalogOccurrence occurrence, CatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        ArgumentNullException.ThrowIfNull(entry);

        if (!occurrence.EntryId.Equals(entry.Id))
        {
            throw new ArgumentException("A stretch is read beside the entry it is a stretch of.", nameof(entry));
        }

        return new CatalogHeard(
            occurrence.StartsAt,
            occurrence.EndsAt,
            KindOf(occurrence.KindOverride, entry.Kind),
            entry.Confidence);
    }

    public static SegmentKind? KindOf(SegmentKind? alone, CatalogKind kind)
        => alone is SegmentKind.Programme && CountsAs(kind) is SegmentKind.Opening or SegmentKind.Ending ? null : alone ?? CountsAs(kind);

    public static SegmentKind? CountsAs(CatalogKind kind) => kind switch
    {
        CatalogKind.Cm or CatalogKind.StationFixture => SegmentKind.Break,
        CatalogKind.ProgrammeFixture => SegmentKind.Programme,
        CatalogKind.Opening => SegmentKind.Opening,
        CatalogKind.Ending => SegmentKind.Ending,
        _ => null,
    };
}

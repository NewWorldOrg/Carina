namespace Carina.Domain.Segments;

public sealed record PlacedOccurrence(CatalogOccurrence Occurrence, SeriesMember Member, TimeSpan? ProgrammeStarts, TimeSpan? ProgrammeEnds)
{
    public static PlacedOccurrence Of(CatalogOccurrence occurrence, ProgrammeCopy? programme)
    {
        ArgumentNullException.ThrowIfNull(occurrence);

        return new PlacedOccurrence(
            occurrence,
            programme?.MemberAs(occurrence.RecordingId) ?? occurrence.Member,
            programme?.ProgrammeStartsAt - programme?.RecordingStartedAt,
            programme?.ProgrammeEndsAt - programme?.RecordingStartedAt);
    }

    public TimeSpan? IntoProgramme => Occurrence.StartsAt - ProgrammeStarts;
}

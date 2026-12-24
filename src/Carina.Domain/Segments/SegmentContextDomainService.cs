namespace Carina.Domain.Segments;

public sealed class SegmentContextDomainService(ICatalogRepository catalog)
{
    public async Task<SegmentContext> OfAsync(LearningExtraction record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        IReadOnlyList<CatalogOccurrence> occurrences = await catalog.OccurrencesInAsync([record.RecordingId], cancellationToken);
        IReadOnlyList<CatalogEntry> found = occurrences.Count is 0
            ? []
            : await catalog.EntriesAsync([.. occurrences.Select(occurrence => occurrence.EntryId).Distinct()], cancellationToken);
        Dictionary<CatalogEntryId, CatalogEntry> entries = found.ToDictionary(entry => entry.Id);

        return SegmentContext.Of(
            record.Programme,
            [.. occurrences.Where(occurrence => entries.ContainsKey(occurrence.EntryId)).Select(occurrence => CatalogHeard.Of(occurrence, entries[occurrence.EntryId]))]);
    }
}

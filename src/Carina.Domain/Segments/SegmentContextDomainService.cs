using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed class SegmentContextDomainService(
    ICatalogRepository catalog,
    ICatalogWorklist programmes,
    IDetectionWorklist readings,
    IHeardWordsRepository words,
    ISponsorSightingRepository sightings)
{
    public async Task<SegmentContext> OfAsync(LearningExtraction record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        IReadOnlyList<CatalogOccurrence> occurrences = await catalog.OccurrencesInAsync([record.RecordingId], cancellationToken);
        IReadOnlyList<CatalogEntry> found = occurrences.Count is 0
            ? []
            : await catalog.EntriesAsync([.. occurrences.Select(occurrence => occurrence.EntryId).Distinct()], cancellationToken);
        Dictionary<CatalogEntryId, CatalogEntry> entries = found.ToDictionary(entry => entry.Id);
        CatalogHeard[] known = [.. occurrences.Where(occurrence => entries.ContainsKey(occurrence.EntryId)).Select(occurrence => CatalogHeard.Of(occurrence, entries[occurrence.EntryId]))];
        IReadOnlyList<HeardWords> heard = await HeardAsync(record.RecordingId, cancellationToken);
        IReadOnlyList<SponsorSighting> seen = await sightings.ListAsync(record.RecordingId, cancellationToken);

        return SegmentContext.Of(record.Programme, known) with
        {
            Others = await OthersAsync(record, cancellationToken),
            Heard = [.. heard.OrderByDescending(place => place.HeardAt).Select(place => place.Place)],
            Seen = [.. seen.OrderByDescending(place => place.SeenAt).Select(place => place.Place)],
        };
    }

    private async Task<IReadOnlyList<HeardWords>> HeardAsync(RecordingId recording, CancellationToken cancellationToken)
        => await words.FindHearingAsync(recording, cancellationToken) is { } finished
            ? [.. (await words.ListAsync(recording, cancellationToken)).Where(heard => heard.Model == finished.Model)]
            : [];

    private async Task<IReadOnlyList<OtherEpisode>> OthersAsync(LearningExtraction record, CancellationToken cancellationToken)
    {
        IReadOnlyList<LearningExtraction> recorded = await programmes.AroundAsync(record.RecordingId, record.Programme.RecordingStartedAt, EpisodesAround.Within, cancellationToken);
        Dictionary<RecordingId, LearningExtraction> records = recorded.ToDictionary(other => other.RecordingId);
        List<OtherEpisode> others = [];

        foreach (RecordingId other in EpisodesAround.Of(record.Programme.MemberAs(record.RecordingId), [.. recorded.Select(near => near.Programme.MemberAs(near.RecordingId))]))
        {
            IReadOnlyList<LearningDataPart> parts = await readings.PartsAsync(other, [LearningDataKind.FrameLights, LearningDataKind.SoundFingerprints], cancellationToken);
            PlacedFrame[] frames = SegmentEvidence.FramesOf(parts);

            if (frames.Length > 0)
            {
                others.Add(new OtherEpisode(frames, SegmentEvidence.FingerprintsOf(parts), records[other].Gaps, ProgrammeSpan.Of(records[other].Programme, frames[^1].At)));
            }
        }

        return others;
    }
}

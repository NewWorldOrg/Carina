using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed record SegmentSurroundings(
    IReadOnlyList<CatalogHeard> Heard,
    IReadOnlyList<PastEpisode> Past);

public sealed class SegmentContextDomainService(
    IDetectionWorklist worklist,
    ICatalogRepository catalog,
    IRecordingDetectionRepository detections)
{
    public async Task<SegmentSurroundings> GatherAsync(
        LearningExtraction record,
        int modelVersion,
        int episodesAmong,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        RecordingId id = record.RecordingId;
        SeriesMember judged = record.Programme.MemberAs(id);
        IReadOnlyList<CatalogHeard> heard = [.. (await HeardInAsync([id], cancellationToken))[id]];
        IReadOnlyList<LearningExtraction> earlier = await worklist.EarlierOnTheStationAsync(judged, episodesAmong, cancellationToken);
        IReadOnlyList<PastEpisode> past = await PastAsync(judged, earlier, modelVersion, cancellationToken);

        return new SegmentSurroundings(heard, past);
    }

    private static TimeSpan Starts(ProgrammeCopy programme) => programme.ProgrammeStartsAt - programme.RecordingStartedAt;

    private static TimeSpan? Ends(ProgrammeCopy programme) => programme.ProgrammeEndsAt - programme.RecordingStartedAt;

    private async Task<ILookup<RecordingId, CatalogHeard>> HeardInAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken)
    {
        IReadOnlyList<CatalogOccurrence> occurrences = recordings.Count is 0 ? [] : await catalog.OccurrencesInAsync(recordings, cancellationToken);
        IReadOnlyList<CatalogEntry> found = occurrences.Count is 0
            ? []
            : await catalog.EntriesAsync([.. occurrences.Select(occurrence => occurrence.EntryId).Distinct()], cancellationToken);
        Dictionary<CatalogEntryId, CatalogEntry> entries = found.ToDictionary(entry => entry.Id);

        return occurrences
            .Where(occurrence => entries.ContainsKey(occurrence.EntryId))
            .ToLookup(occurrence => occurrence.RecordingId, occurrence => CatalogHeard.Of(occurrence, entries[occurrence.EntryId]));
    }

    private async Task<IReadOnlyList<PastEpisode>> PastAsync(
        SeriesMember judged,
        IReadOnlyList<LearningExtraction> earlier,
        int modelVersion,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IReadOnlyList<RecordingId>> sharers = await catalog.SoundSharersAsync(cancellationToken);
        RecordingId[] sharing = [.. sharers.Where(group => group.Contains(judged.RecordingId)).SelectMany(group => group).Distinct()];
        IReadOnlyList<LearningExtraction> elsewhere = sharing.Length is 0 ? [] : await worklist.RecordsAsync(sharing, cancellationToken);
        Dictionary<RecordingId, ProgrammeCopy> copies = earlier
            .Concat(elsewhere.Where(record => record.Programme.RecordingStartedAt < judged.StartedAt))
            .Where(record => !record.RecordingId.Equals(judged.RecordingId))
            .DistinctBy(record => record.RecordingId)
            .ToDictionary(record => record.RecordingId, record => record.Programme);
        IReadOnlyList<SeriesMember> series = SeriesLinks.SharingSound(sharers).SeriesOf(judged, [.. copies.Select(pair => pair.Value.MemberAs(pair.Key))]);

        if (series.Count is 0)
        {
            return [];
        }

        RecordingId[] members = [.. series.Select(member => member.RecordingId)];
        Dictionary<RecordingId, RecordingDetection> detected = (await detections.ListAsync(members, modelVersion, cancellationToken))
            .Where(detection => detection.State is not SegmentDetectionState.Discarded)
            .ToDictionary(detection => detection.RecordingId);

        return
        [
            .. members
                .Where(detected.ContainsKey)
                .Select(member => new PastEpisode(member, Starts(copies[member]), Ends(copies[member]), detected[member].InTheProgramme)),
        ];
    }
}

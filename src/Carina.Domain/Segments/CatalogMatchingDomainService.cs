using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed record CatalogNeighbour(RecordingId Recording, IReadOnlyList<SoundSpan> Explained);

public sealed class CatalogMatchingDomainService(ICatalogWorklist worklist, ICatalogRepository catalog)
{
    public async Task<IReadOnlyList<CatalogNeighbour>> AroundAsync(
        LearningExtraction heard,
        TimeSpan around,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heard);

        IReadOnlyList<LearningExtraction> others = await worklist.AroundAsync(heard.RecordingId, heard.Programme.RecordingStartedAt, around, cancellationToken);
        ILookup<RecordingId, SoundSpan> explained = (await catalog.OccurrencesInAsync([.. others.Select(other => other.RecordingId)], cancellationToken))
            .ToLookup(occurrence => occurrence.RecordingId, occurrence => occurrence.Span);

        return [.. others.Select(other => new CatalogNeighbour(other.RecordingId, [.. explained[other.RecordingId]]))];
    }

    public async Task<CatalogKnowledge> KnowledgeOfMatchesAsync(
        RecordingId id,
        IReadOnlyList<SoundMatch> matches,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(matches);

        HashSet<CatalogEntryId> named = [.. matches.Select(match => match.Other).OfType<EntrySound>().Select(entry => entry.Entry)];
        IReadOnlyList<CatalogOccurrence> occurrences = await catalog.OccurrencesOfAsync(named, cancellationToken);
        IEnumerable<RecordingId> recorded = matches.Select(match => match.Other).OfType<RecordedSound>().Select(other => other.Recording);
        RecordingId[] involved = [.. recorded.Append(id).Concat(occurrences.Select(occurrence => occurrence.RecordingId)).Distinct()];
        IReadOnlyList<CatalogEntry> kept = named.Count is 0 ? [] : await catalog.EntriesAsync(named, cancellationToken);

        return await KnowingAsync(kept, occurrences, involved, cancellationToken);
    }

    public async Task<CatalogKnowledge> KnowledgeOfEntryAsync(CatalogEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        IReadOnlyList<CatalogOccurrence> occurrences = await catalog.OccurrencesOfAsync([entry.Id], cancellationToken);
        RecordingId[] involved = [.. occurrences.Select(occurrence => occurrence.RecordingId).Distinct()];

        return await KnowingAsync([entry], occurrences, involved, cancellationToken);
    }

    public async Task<IReadOnlyList<RecordingId>> HeardAnewAsync(CatalogChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        IReadOnlyList<CatalogOccurrence> heard = change.Recast.Count is 0 ? [] : await catalog.OccurrencesOfAsync(change.Recast, cancellationToken);
        HashSet<CatalogEntryId> known = [.. change.Reestimated.Where(entry => entry.Kind is not CatalogKind.Unknown).Select(entry => entry.Id)];

        return
        [
            .. heard
                .Concat(change.Overridden)
                .Concat(change.Found.Where(occurrence => known.Contains(occurrence.EntryId)))
                .Select(occurrence => occurrence.RecordingId)
                .Distinct(),
        ];
    }

    public async Task<IReadOnlyList<RecordingId>> LookingAtAsync(LearningExtraction arrived, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arrived);

        IReadOnlyList<LearningExtraction> recorded = await worklist.AroundAsync(arrived.RecordingId, arrived.Programme.RecordingStartedAt, EpisodesAround.Within, cancellationToken);

        return EpisodesAround.LookingAt(arrived.Programme.MemberAs(arrived.RecordingId), [.. recorded.Select(other => other.Programme.MemberAs(other.RecordingId))]);
    }

    private async Task<CatalogKnowledge> KnowingAsync(
        IReadOnlyList<CatalogEntry> entries,
        IReadOnlyList<CatalogOccurrence> occurrences,
        RecordingId[] involved,
        CancellationToken cancellationToken)
        => new(
            entries,
            occurrences,
            await worklist.ProgrammesAsync(involved, cancellationToken),
            SeriesLinks.SharingSound(await catalog.SoundSharersAsync(cancellationToken)),
            await catalog.SurroundingsAsync(involved, cancellationToken));
}

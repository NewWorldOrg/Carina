using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed record LearningCandidate(SeriesMember Recording, TimeSpan ReadThrough);

public static class LearningSelection
{
    public const int MostOfASeries = 12;

    public static readonly TimeSpan MostAtOnce = TimeSpan.FromHours(120);

    public static IReadOnlyList<RecordingId> Choose(IReadOnlyList<LearningCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        Dictionary<string, int> chosenOf = [];
        List<RecordingId> chosen = [];
        TimeSpan left = MostAtOnce;

        foreach (LearningCandidate candidate in NewestFirst(OnePerEpisode(candidates)))
        {
            string series = candidate.Recording.SeriesName ?? candidate.Recording.RecordingId.Wire;
            int already = chosenOf.GetValueOrDefault(series);

            if (already < MostOfASeries && candidate.ReadThrough <= left)
            {
                chosenOf[series] = already + 1;
                chosen.Add(candidate.Recording.RecordingId);
                left -= candidate.ReadThrough;
            }
        }

        return chosen;
    }

    private static IEnumerable<LearningCandidate> OnePerEpisode(IReadOnlyList<LearningCandidate> candidates)
        => SeriesLinks.GroupByEpisode(candidates, candidate => candidate.Recording)
            .Select(episode => NewestFirst(episode).MaxBy(candidate => candidate.ReadThrough)!);

    private static IEnumerable<LearningCandidate> NewestFirst(IEnumerable<LearningCandidate> candidates)
        => candidates.OrderByDescending(candidate => candidate.Recording.StartedAt).ThenBy(candidate => candidate.Recording.RecordingId.Value);
}

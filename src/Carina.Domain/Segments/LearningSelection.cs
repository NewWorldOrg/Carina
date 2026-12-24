using Carina.Domain.Channels;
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

        foreach (LearningCandidate candidate in NewestFirst(OnePerBroadcast(candidates)))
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

    private static IEnumerable<LearningCandidate> OnePerBroadcast(IEnumerable<LearningCandidate> candidates)
        => NewestFirst(candidates)
            .OrderByDescending(candidate => candidate.ReadThrough)
            .DistinctBy(candidate => candidate.Recording.Episode)
            .DistinctBy(candidate => BroadcastOf(candidate.Recording));

    private static IEnumerable<LearningCandidate> NewestFirst(IEnumerable<LearningCandidate> candidates)
        => candidates.OrderByDescending(candidate => candidate.Recording.StartedAt).ThenBy(candidate => candidate.Recording.RecordingId.Value);

    private static (NetworkId Station, DateTime? Starts, string Series) BroadcastOf(SeriesMember recording)
        => (
            recording.NetworkId,
            recording.ProgrammeStartsAt,
            recording is { ProgrammeStartsAt: not null, SeriesName: string series } ? series : recording.RecordingId.Wire);
}

using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public static class EpisodesAround
{
    public const int EachWay = 2;

    public static readonly TimeSpan Within = TimeSpan.FromDays(92);

    public static IReadOnlyList<RecordingId> Of(SeriesMember recording, IReadOnlyCollection<SeriesMember> recorded)
    {
        ArgumentNullException.ThrowIfNull(recording);
        ArgumentNullException.ThrowIfNull(recorded);

        SeriesMember[] others = [.. recorded.Where(other => !other.IsOfTheSameEpisodeAs(recording)).OrderBy(other => other.StartedAt).ThenBy(other => other.RecordingId.Value)];
        SeriesMember[] named = [.. others.Where(other => SeriesLinks.AreNamedAsOne(recording, other))];
        SeriesMember[] ofTheWork = [.. named.Where(other => SeriesNames.Same(recording.Episode?.Title, other.Episode?.Title))];
        SeriesMember[] series = ofTheWork.Length > 0 ? ofTheWork : named.Length > 0 ? named : [.. others.Where(other => SeriesLinks.AreInOneWeeklySlot(recording, other))];
        List<SeriesMember> before = Nearest(series.Where(other => other.StartedAt < recording.StartedAt).Reverse());
        List<SeriesMember> after = Nearest(series.Where(other => other.StartedAt >= recording.StartedAt && !before.Exists(other.IsOfTheSameEpisodeAs)));

        return [.. before.AsEnumerable().Reverse().Concat(after).Select(other => other.RecordingId)];
    }

    public static IReadOnlyList<RecordingId> LookingAt(SeriesMember arrived, IReadOnlyCollection<SeriesMember> recorded)
    {
        ArgumentNullException.ThrowIfNull(arrived);
        ArgumentNullException.ThrowIfNull(recorded);

        SeriesMember[] all = [.. recorded.Where(other => !other.RecordingId.Equals(arrived.RecordingId)), arrived];

        return
        [
            .. all
                .Where(recording => SeriesLinks.AreNamedAsOne(recording, arrived) || SeriesLinks.AreInOneWeeklySlot(recording, arrived))
                .Where(recording => Of(recording, all).Contains(arrived.RecordingId))
                .Select(recording => recording.RecordingId),
        ];
    }

    private static List<SeriesMember> Nearest(IEnumerable<SeriesMember> others)
    {
        List<SeriesMember> nearest = [];

        foreach (SeriesMember other in others.TakeWhile(_ => nearest.Count < EachWay).Where(other => !nearest.Exists(other.IsOfTheSameEpisodeAs)))
        {
            nearest.Add(other);
        }

        return nearest;
    }
}

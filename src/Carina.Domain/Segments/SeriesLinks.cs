using Carina.Domain.Channels;
using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed record SeriesMember(
    RecordingId RecordingId,
    NetworkId NetworkId,
    ServiceId ServiceId,
    string? SeriesName,
    DateTime StartedAt,
    DateTime? ProgrammeStartsAt = null,
    NumberedEpisode? Episode = null,
    string? ProgrammeName = null)
{
    public bool IsOfTheSameEpisodeAs(SeriesMember other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return RecordingId.Equals(other.RecordingId) || IsTheSameBroadcastAs(other) || (Episode is not null && Episode == other.Episode);
    }

    private bool IsTheSameBroadcastAs(SeriesMember other)
        => ProgrammeStartsAt is not null
           && ProgrammeStartsAt == other.ProgrammeStartsAt
           && NetworkId.Equals(other.NetworkId)
           && (ServiceId.Equals(other.ServiceId) || (!NetworkId.IsOfASatellite && SeriesNames.Same(ProgrammeName, other.ProgrammeName)));
}

public sealed class SeriesLinks
{
    public static readonly TimeSpan StartsWithin = TimeSpan.FromMinutes(90);

    public static readonly TimeSpan EpisodesApart = TimeSpan.FromDays(6);

    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    private readonly Dictionary<RecordingId, int> soundGroups;

    private SeriesLinks(Dictionary<RecordingId, int> soundGroups)
    {
        this.soundGroups = soundGroups;
    }

    public static SeriesLinks None { get; } = new([]);

    public static bool AnotherEpisodeInTheSlot(SeriesMember member, IReadOnlyList<SeriesMember> series)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(series);

        SeriesMember[] atThisHour = [.. series.Where(episode => AtOneHour(episode, member))];

        return atThisHour.Any(episode => WeeksApart(episode.StartedAt, member.StartedAt))
               && atThisHour.All(episode => (episode.StartedAt - member.StartedAt).Duration() >= EpisodesApart);
    }

    public static bool AreNamedAsOne(SeriesMember one, SeriesMember other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return SeriesNames.Same(one.SeriesName, other.SeriesName) || Neighbours(one, other);
    }

    public static bool AreInOneWeeklySlot(SeriesMember one, SeriesMember other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return AtOneHour(one, other) && WeeksApart(one.StartedAt, other.StartedAt);
    }

    public static SeriesLinks SharingSound(IEnumerable<IReadOnlyCollection<RecordingId>> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        Dictionary<RecordingId, int> soundGroups = [];
        List<IReadOnlyCollection<RecordingId>> listed = [.. groups];
        int[] parents = [.. Enumerable.Range(0, listed.Count)];

        for (int group = 0; group < listed.Count; group++)
        {
            foreach (RecordingId recording in listed[group])
            {
                if (soundGroups.TryGetValue(recording, out int earlier))
                {
                    parents[Root(parents, group)] = Root(parents, earlier);
                }

                soundGroups[recording] = group;
            }
        }

        return new SeriesLinks(soundGroups.ToDictionary(pair => pair.Key, pair => Root(parents, pair.Value)));
    }

    public static IReadOnlyList<IReadOnlyList<T>> GroupByEpisode<T>(IReadOnlyList<T> items, Func<T, SeriesMember> member)
        => Group(items, member, (one, other) => one.IsOfTheSameEpisodeAs(other));

    public bool Link(SeriesMember one, SeriesMember other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return one.IsOfTheSameEpisodeAs(other) || ShareSound(one, other) || Neighbours(one, other);
    }

    public IReadOnlyList<IReadOnlyList<SeriesMember>> Group(IReadOnlyList<SeriesMember> members) => Group(members, member => member);

    public IReadOnlyList<IReadOnlyList<T>> Group<T>(IReadOnlyList<T> items, Func<T, SeriesMember> member) => Group(items, member, Link);

    public IReadOnlyList<IReadOnlyList<T>> GroupByWork<T>(IReadOnlyList<T> items, Func<T, SeriesMember> member)
        => Group(items, member, (one, other) => SeriesNames.MayBeOneWork(one.SeriesName, other.SeriesName) || Link(one, other));

    private static IReadOnlyList<IReadOnlyList<T>> Group<T>(IReadOnlyList<T> items, Func<T, SeriesMember> member, Func<SeriesMember, SeriesMember, bool> link)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(member);

        SeriesMember[] members = [.. items.Select(member)];
        int[] parents = [.. Enumerable.Range(0, members.Length)];

        for (int one = 0; one < members.Length; one++)
        {
            for (int other = one + 1; other < members.Length; other++)
            {
                if (link(members[one], members[other]))
                {
                    parents[Root(parents, other)] = Root(parents, one);
                }
            }
        }

        return
        [
            .. Enumerable.Range(0, members.Length)
                .GroupBy(at => Root(parents, at))
                .OrderBy(group => group.Min())
                .Select(group => (IReadOnlyList<T>)[.. group.Order().Select(at => items[at])]),
        ];
    }

    private bool ShareSound(SeriesMember one, SeriesMember other)
        => soundGroups.TryGetValue(one.RecordingId, out int oneGroup)
           && soundGroups.TryGetValue(other.RecordingId, out int otherGroup)
           && oneGroup == otherGroup;

    private static bool Neighbours(SeriesMember one, SeriesMember other)
        => AtOneHour(one, other) && SeriesNames.Link(one.SeriesName, other.SeriesName);

    private static bool AtOneHour(SeriesMember one, SeriesMember other)
        => one.NetworkId.Equals(other.NetworkId)
           && one.ServiceId.Equals(other.ServiceId)
           && ApartInTheDay(one.StartedAt, other.StartedAt) <= StartsWithin;

    private static bool WeeksApart(DateTime one, DateTime other)
    {
        TimeSpan apart = (one - other).Duration();
        long weeks = (long)Math.Round(apart / Week, MidpointRounding.AwayFromZero);

        return weeks >= 1 && (apart - (Week * weeks)).Duration() <= StartsWithin;
    }

    private static TimeSpan ApartInTheDay(DateTime one, DateTime other)
    {
        TimeSpan apart = (one.TimeOfDay - other.TimeOfDay).Duration();

        return apart > Day / 2 ? Day - apart : apart;
    }

    private static int Root(int[] parents, int at)
    {
        while (parents[at] != at)
        {
            parents[at] = parents[parents[at]];
            at = parents[at];
        }

        return at;
    }
}

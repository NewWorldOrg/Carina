using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Api.Tests.Feature.Segments;

internal static class WeeklyEpisodes
{
    private static readonly DateTime First = new(2026, 9, 1, 15, 0, 0, DateTimeKind.Utc);

    public static IReadOnlyList<ThemeQuestion> Asking(SegmentKind kind, int weeks, params string[] series)
        => [.. series.SelectMany(name => Enumerable.Range(0, weeks).Select(week => Asked(kind, name, First.AddDays(7 * week))))];

    private static ThemeQuestion Asked(SegmentKind kind, string series, DateTime startedAt)
    {
        ThemePlace theme = Place(kind, 60, 140);

        return new ThemeQuestion(
            new SeriesMember(RecordingId.New(), new NetworkId(1), new ServiceId(1), series, startedAt),
            kind,
            [Candidate(theme, 1), Candidate(Place(kind, 200, 280), -1)])
        {
            Decided = theme,
            IsDecidedByOtherEpisodes = true,
        };
    }

    private static ThemePlace Place(SegmentKind kind, double starts, double ends) => new(kind, TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(ends));

    private static ThemeCandidate Candidate(ThemePlace place, double level)
        => new(place, [.. Enum.GetValues<ThemeClue>().Select(clue => clue is ThemeClue.Level ? level : 0)]);
}

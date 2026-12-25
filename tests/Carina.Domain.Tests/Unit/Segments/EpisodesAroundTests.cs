using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class EpisodesAroundTests
{
    private static readonly DateTime First = new(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory(DisplayName = "BR-CD-022: an episode is compared with the two recorded before it and the two recorded after it")]
    [InlineData(1, new[] { 2, 3 })]
    [InlineData(2, new[] { 1, 3, 4 })]
    [InlineData(4, new[] { 2, 3, 5, 6 })]
    [InlineData(7, new[] { 5, 6 })]
    public void TwoEachWay(int week, int[] around)
    {
        SeriesMember[] season = [.. Enumerable.Range(1, 7).Select(number => Episode(number, number))];

        Assert.Equal(Ids(season, around), EpisodesAround.Of(season[week - 1], [.. season.Reverse()]));
    }

    [Fact(DisplayName = "BR-CD-022: another recording of the same episode is not one of them")]
    public void AnotherRecordingOfTheEpisodeIsNone()
    {
        SeriesMember[] season = [Episode(1, 1), Episode(2, 2), Episode(3, 3), Episode(3, 4), Episode(3, 5), Episode(4, 6)];

        Assert.Equal(Ids(season, 1, 2, 6), EpisodesAround.Of(season[2], season));
        Assert.Equal(Ids(season, 1, 2, 6), EpisodesAround.Of(season[4], season));
    }

    [Fact(DisplayName = "BR-CD-022: an episode recorded twice is one of them once, by its nearest recording, and leaves the other place to the next episode")]
    public void AnEpisodeRecordedTwiceCountsOnce()
    {
        SeriesMember[] season = [Episode(1, 1), Episode(2, 2), Episode(2, 3), Episode(3, 4), Episode(4, 5), Episode(4, 6), Episode(5, 7), Episode(6, 8)];

        Assert.Equal(Ids(season, 1, 3, 5, 7), EpisodesAround.Of(season[3], season));
    }

    [Fact(DisplayName = "BR-CD-022: an episode recorded before and again after is one of them once, by the recording before, and leaves the other place to the next episode")]
    public void AnEpisodeRecordedBeforeAndAfterCountsOnce()
    {
        SeriesMember[] season = [Episode(1, 1), Episode(2, 2), Episode(3, 3), Episode(2, 4), Episode(4, 5), Episode(5, 6)];

        Assert.Equal(Ids(season, 1, 2, 5, 6), EpisodesAround.Of(season[2], season));
        Assert.Equal(Ids(season, 2), EpisodesAround.Of(season[2], season[1..4]));
    }

    [Fact(DisplayName = "BR-CD-022: two recordings started at one moment are ordered by their ids, so that the same are chosen every time")]
    public void TheSameAreChosenEveryTime()
    {
        SeriesMember here = Episode(1, 1);
        SeriesMember[] together = [.. Enumerable.Range(2, 4).Select(number => Episode(number, 2) with { ServiceId = new ServiceId(60_001 + number) }).OrderBy(member => member.RecordingId.Value)];

        Assert.Equal([together[0].RecordingId, together[1].RecordingId], EpisodesAround.Of(here, [here, .. together]));
        Assert.Equal([together[0].RecordingId, together[1].RecordingId], EpisodesAround.Of(here, [.. together.Reverse(), here]));
    }

    [Fact(DisplayName = "BR-CD-022: the episodes are those of the same name, on whatever station and at whatever hour, and of names of which one begins the other, those at the same station and hour alone")]
    public void TheNameTellsTheEpisodes()
    {
        SeriesMember here = Episode(1, 1);
        SeriesMember elsewhere = Episode(2, 2) with { NetworkId = new NetworkId(40_002), StartedAt = First.AddDays(14).AddHours(9) };
        SeriesMember longer = Episode(3, 3) with { SeriesName = "架空の物語 特別編" };
        SeriesMember longerElsewhere = longer with { RecordingId = RecordingId.New(), ServiceId = new ServiceId(60_002) };
        SeriesMember other = Episode(4, 4) with { SeriesName = "別の番組", Episode = null };

        Assert.Equal([elsewhere.RecordingId, longer.RecordingId], EpisodesAround.Of(here, [elsewhere, longerElsewhere, longer, other]));
    }

    [Fact(DisplayName = "BR-CD-022: of the recordings of one name, those of the same title before the number are the episodes, as a slot that shows one work after another names them, and all of them where none has the title")]
    public void TheTitleBeforeTheNumberTellsTheWork()
    {
        SeriesMember[] slot = [Work("前の作品", 24, 1), Work("前の作品", 25, 2), Work("次の作品", 1, 3), Work("次の作品", 2, 4)];

        Assert.Equal(Ids(slot, 4), EpisodesAround.Of(slot[2], slot));
        Assert.Equal(Ids(slot, 1), EpisodesAround.Of(slot[1], slot));
        Assert.Equal(Ids(slot, 1, 2), EpisodesAround.Of(slot[2], slot[..3]));
        Assert.Equal(Ids(slot, 3), EpisodesAround.LookingAt(slot[3], slot[..3]));
        Assert.Equal(Ids(slot, 2, 4), EpisodesAround.Of(slot[2] with { Episode = null }, [slot[1], slot[3]]));

        SeriesMember Work(string work, int number, int week) => Episode(number, week) with { Episode = new NumberedEpisode($"架空の枠 {work}", number) };
    }

    [Fact(DisplayName = "BR-CD-022: where no recording has the name, the episodes are those of the same station and hour whole weeks apart, as a programme named after each week's subject has")]
    public void WithoutTheNameTheWeeklySlotTells()
    {
        SeriesMember[] slot = [.. Enumerable.Range(1, 5).Select(week => Episode(week, week) with { SeriesName = $"週ごとに替わる題{week}", Episode = null })];
        SeriesMember nextDay = slot[3] with { RecordingId = RecordingId.New(), StartedAt = slot[3].StartedAt.AddDays(1), SeriesName = "次の日の番組" };
        SeriesMember elsewhere = slot[3] with { RecordingId = RecordingId.New(), ServiceId = new ServiceId(60_002), SeriesName = "別の局の番組" };

        Assert.Equal(Ids(slot, 1, 2, 4, 5), EpisodesAround.Of(slot[2], [.. slot, nextDay, elsewhere]));
        Assert.Equal(Ids(slot, 5), EpisodesAround.Of(slot[2], [.. slot[..4], slot[4] with { SeriesName = slot[2].SeriesName }]));
    }

    [Fact(DisplayName = "BR-CD-004: a new recording is looked at by the recordings of its weekly slot, unless they have others of their own name")]
    public void TheWeeklySlotLooksAtANewRecording()
    {
        SeriesMember[] slot = [.. Enumerable.Range(1, 4).Select(week => Episode(week, week) with { SeriesName = $"週ごとに替わる題{week}", Episode = null })];
        SeriesMember again = slot[1] with { RecordingId = RecordingId.New(), StartedAt = slot[1].StartedAt.AddDays(3), ProgrammeStartsAt = slot[1].StartedAt.AddDays(3) };

        Assert.Equal(Ids(slot, 2, 3), EpisodesAround.LookingAt(slot[3], slot));
        Assert.Equal(Ids(slot, 3), EpisodesAround.LookingAt(slot[3], [.. slot, again]));
    }

    [Fact(DisplayName = "BR-CD-004: a new recording is looked at by the episodes that are compared with it, and by no other")]
    public void ANewRecordingIsLookedAtByThoseComparedWithIt()
    {
        SeriesMember[] season = [.. Enumerable.Range(1, 7).Select(number => Episode(number, number))];

        Assert.Equal(Ids(season, 5, 6), EpisodesAround.LookingAt(season[6], season));
        Assert.Equal(Ids(season, 2, 3, 5, 6), EpisodesAround.LookingAt(season[3], [.. season.Where(episode => episode != season[3])]));
    }

    [Fact(DisplayName = "BR-CD-004: both recordings of an episode recorded twice look at a new one, and so does the episode before them")]
    public void BothRecordingsOfAnEpisodeLookAtANewOne()
    {
        SeriesMember[] season = [Episode(1, 1), Episode(2, 2), Episode(2, 3), Episode(3, 4)];

        Assert.Equal(Ids(season, 1, 2, 3), EpisodesAround.LookingAt(season[3], season));
    }

    private static RecordingId[] Ids(SeriesMember[] season, params int[] numbers) => [.. numbers.Select(number => season[number - 1].RecordingId)];

    private static SeriesMember Episode(int number, int week)
        => new(
            RecordingId.New(),
            new NetworkId(40_001),
            new ServiceId(60_001),
            "架空の物語",
            First.AddDays(7 * week),
            First.AddDays(7 * week),
            new NumberedEpisode("架空の物語", number),
            $"架空の物語 第{number}話");
}

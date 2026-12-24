using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SeriesLinksTests
{
    private static readonly DateTime Evening = new(2026, 10, 5, 13, 0, 0, DateTimeKind.Utc);

    private static readonly NumberedEpisode Fifth = new("架空の物語", 5);

    [Fact(DisplayName = "two recordings on the same station under the same series name and about the same time are one series")]
    public void TheSameNameStationAndTimeAreOneSeries()
    {
        SeriesMember first = Member(1, "架空の物語", Evening);
        SeriesMember second = Member(1, "架空の物語", Evening.AddDays(7).AddMinutes(30));

        Assert.True(SeriesLinks.None.Link(first, second));
    }

    [Fact(DisplayName = "a series name that begins another by at least four characters links them")]
    public void ASharedHeadOfFourCharactersLinks()
    {
        SeriesMember shorter = Member(1, "架空の物語", Evening);
        SeriesMember longer = Member(1, "架空の物語スペシャル", Evening.AddDays(7));

        Assert.True(SeriesLinks.None.Link(shorter, longer));
        Assert.True(SeriesNames.Link("架空の物", "架空の物語"));
        Assert.False(SeriesNames.Link("架空の", "架空の物語"));
        Assert.False(SeriesNames.Link("架空の物語A", "架空の物語B"));
        Assert.False(SeriesNames.Link(null, "架空の物語"));
    }

    [Fact(DisplayName = "another station, another time of day or another name is another series")]
    public void AnotherStationTimeOrNameIsAnotherSeries()
    {
        SeriesMember first = Member(1, "架空の物語", Evening);

        Assert.False(SeriesLinks.None.Link(first, Member(2, "架空の物語", Evening.AddDays(7))));
        Assert.False(SeriesLinks.None.Link(first, Member(1, "架空の物語", Evening.AddDays(7)) with { NetworkId = new NetworkId(2) }));
        Assert.False(SeriesLinks.None.Link(first, Member(1, "架空の物語", Evening.AddDays(7)) with { ServiceId = new ServiceId(2) }));
        Assert.False(SeriesLinks.None.Link(first, Member(1, "架空の物語", Evening.AddDays(7).AddMinutes(91))));
        Assert.False(SeriesLinks.None.Link(first, Member(1, "別の架空の話", Evening.AddDays(7))));
    }

    [Fact(DisplayName = "BR-CD-011: two recordings on one service of a programme the guide starts at the same time are one episode, and link whatever their names")]
    public void TwoRecordingsOfOneBroadcastAreOneEpisode()
    {
        SeriesMember first = Broadcast(1, 1, "架空の物語");
        SeriesMember again = Broadcast(1, 1, null) with { StartedAt = Evening.AddSeconds(4) };
        SeriesMember elsewhere = Broadcast(2, 1, "架空の物語");
        SeriesMember weekLater = first with { RecordingId = RecordingId.New(), ProgrammeStartsAt = first.ProgrammeStartsAt!.Value.AddDays(7) };
        SeriesMember unplaced = Member(1, "架空の物語", Evening);

        Assert.True(OneEpisode(first, again));
        Assert.True(SeriesLinks.None.Link(first, again));
        Assert.False(OneEpisode(first, elsewhere));
        Assert.False(OneEpisode(first, weekLater));
        Assert.True(OneEpisode(unplaced, unplaced));
        Assert.False(OneEpisode(unplaced, Member(1, "架空の物語", Evening)));
        Assert.False(OneEpisode(first, unplaced));
        Assert.False(SeriesLinks.None.Link(again, elsewhere));
    }

    [Fact(DisplayName = "BR-CD-011: two services of a station that start a programme of one name at the same time broadcast one episode, and two programmes when the names are not the same or not known, whatever series they are kept under")]
    public void ABroadcastOnTwoServicesOfItsStationIsOneEpisode()
    {
        SeriesMember main = Broadcast(1, 1, "架空の物語");
        SeriesMember beside = Broadcast(1, 2, "架空の物語");
        SeriesMember another = Broadcast(1, 2, "架空の物語スペシャル");
        SeriesMember underTheSameWords = beside with { ProgrammeName = "架空の物語「架空の副題」" };
        SeriesMember later = beside with { ProgrammeStartsAt = beside.ProgrammeStartsAt!.Value.AddMinutes(30) };

        Assert.True(OneEpisode(main, beside));
        Assert.True(SeriesLinks.None.Link(main, beside));
        Assert.False(OneEpisode(main, another));
        Assert.False(SeriesLinks.None.Link(main, another));
        Assert.False(OneEpisode(main, underTheSameWords));
        Assert.True(OneEpisode(main with { SeriesName = null }, beside));
        Assert.False(OneEpisode(main, later));
        Assert.False(OneEpisode(Broadcast(1, 1, null), Broadcast(1, 2, null)));
    }

    [Theory(DisplayName = "BR-CD-011: the broadcasters of a satellite share one network, so on another service of it a programme of one name at the same time is another broadcast")]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(7)]
    public void ABroadcastOnAnotherServiceOfASatelliteIsAnotherEpisode(int satellite)
    {
        SeriesMember one = Broadcast(satellite, 1, "架空の物語");

        Assert.True(OneEpisode(one, Broadcast(satellite, 1, "架空の物語")));
        Assert.False(OneEpisode(one, Broadcast(satellite, 2, "架空の物語")));
        Assert.True(OneEpisode(one with { Episode = Fifth }, Broadcast(satellite, 2, "架空の物語") with { Episode = Fifth }));
    }

    [Fact(DisplayName = "BR-CD-011: an episode of one number under one title is one episode whenever and wherever it is broadcast again, and without a number it is another")]
    public void ANumberedEpisodeBroadcastAgainIsOneEpisode()
    {
        SeriesMember first = Broadcast(1, 1, "架空の物語") with { Episode = Fifth };
        SeriesMember rerun = Member(2, "架空の物語", Evening.AddDays(3).AddHours(5)) with { Episode = Fifth };

        Assert.True(OneEpisode(first, rerun));
        Assert.True(SeriesLinks.None.Link(first, rerun));
        Assert.True(OneEpisode(first, rerun with { SeriesName = "架空の物語 架空の副題" }));
        Assert.False(OneEpisode(first, rerun with { Episode = Fifth with { Number = 6 } }));
        Assert.False(OneEpisode(first, rerun with { Episode = Fifth with { Title = "架空の物語 第2期" } }));
        Assert.False(OneEpisode(first, rerun with { Episode = null }));
        Assert.False(OneEpisode(first with { Episode = null }, rerun with { Episode = null }));
    }

    [Fact(DisplayName = "BR-CD-011: recordings of one episode are grouped through one another")]
    public void RecordingsOfOneEpisodeAreGroupedThroughOneAnother()
    {
        SeriesMember renamed = Broadcast(1, 1, "架空の物語スペシャル");
        SeriesMember main = Broadcast(1, 1, "架空の物語") with { Episode = Fifth };
        SeriesMember next = Member(1, "架空の物語", Evening.AddDays(7)) with { Episode = Fifth with { Number = 6 } };
        SeriesMember rerun = Member(2, "架空の物語", Evening.AddDays(3)) with { Episode = Fifth };

        Assert.Equal([[renamed, main, rerun], [next]], SeriesLinks.GroupByEpisode([renamed, next, main, rerun], member => member));
    }

    [Fact(DisplayName = "the time of day is compared around midnight")]
    public void TheTimeOfDayIsComparedAroundMidnight()
    {
        DateTime lateNight = new(2026, 10, 5, 23, 30, 0, DateTimeKind.Utc);

        Assert.True(SeriesLinks.None.Link(Member(1, "架空の物語", lateNight), Member(1, "架空の物語", lateNight.AddDays(7).AddMinutes(60))));
    }

    [Fact(DisplayName = "two stretches of one recording are always one series, even with no series name")]
    public void OneRecordingIsOneSeries()
    {
        RecordingId recording = RecordingId.New();
        SeriesMember first = new(recording, new NetworkId(1), new ServiceId(1), null, Evening);
        SeriesMember second = new(recording, new NetworkId(1), new ServiceId(1), null, Evening);

        Assert.True(SeriesLinks.None.Link(first, second));
        Assert.False(SeriesLinks.None.Link(first, Member(1, null, Evening)));
    }

    [Fact(DisplayName = "recordings that share the sound of a programme fixture are one series whatever their names")]
    public void SharedFixtureSoundLinksRecordings()
    {
        SeriesMember first = Member(1, "架空の物語", Evening);
        SeriesMember renamed = Member(1, "まるで違う架空の名前", Evening.AddDays(7));
        SeriesLinks links = SeriesLinks.SharingSound([[first.RecordingId, renamed.RecordingId]]);

        Assert.False(SeriesLinks.None.Link(first, renamed));
        Assert.True(links.Link(first, renamed));
    }

    [Fact(DisplayName = "BR-CD-011: another episode in a weekly slot is on the station, a whole number of weeks away on the same day of the week, and no nearer than six days to an episode at about the same time of day")]
    public void AnotherEpisodeInTheSlotIsAWeekAway()
    {
        SeriesMember[] series = [Member(1, "架空の物語", Evening), Member(1, "架空の物語", Evening.AddDays(7))];

        Assert.True(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, "まるで違う架空の名前", Evening.AddDays(14).AddMinutes(80)), series));
        Assert.True(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(21).AddMinutes(-90)), series));
        Assert.False(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(15)), series));
        Assert.False(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(7).AddMinutes(60)), series));
        Assert.False(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(14).AddMinutes(100)), series));
        Assert.False(SeriesLinks.AnotherEpisodeInTheSlot(Member(2, null, Evening.AddDays(14)), series));
        Assert.False(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(14)), [.. series, Member(1, "架空の物語", Evening.AddDays(15).AddMinutes(90))]));
        Assert.True(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(14)), [.. series, Member(1, "架空の物語", Evening.AddDays(15).AddMinutes(91))]));
        Assert.True(SeriesLinks.AnotherEpisodeInTheSlot(Member(1, null, Evening.AddDays(14)), [.. series, Member(2, "架空の物語", Evening.AddDays(15))]));
    }

    [Fact(DisplayName = "linked recordings are grouped through one another")]
    public void LinkedRecordingsAreGroupedThroughOneAnother()
    {
        SeriesMember first = Member(1, "架空の物語", Evening);
        SeriesMember second = Member(1, "架空の物語", Evening.AddDays(7).AddMinutes(80));
        SeriesMember third = Member(1, "架空の物語", Evening.AddDays(14).AddMinutes(160));
        SeriesMember elsewhere = Member(2, "架空の物語", Evening);

        IReadOnlyList<IReadOnlyList<SeriesMember>> groups = SeriesLinks.None.Group([first, second, third, elsewhere]);

        Assert.Equal(2, groups.Count);
        Assert.Equal([first, second, third], groups[0]);
        Assert.Equal([elsewhere], groups[1]);
    }

    [Fact(DisplayName = "BR-CD-027: for learning, recordings whose names may be of one work are one series whatever station and hour they were broadcast at, and so are those the sound joins")]
    public void RecordingsOfOneWorkAreGrouped()
    {
        SeriesMember first = Member(1, "架空の物語", Evening);
        SeriesMember rerun = Member(2, "特別編 架空の物語", Evening.AddDays(3).AddHours(5));
        SeriesMember other = Member(1, "べつの航海", Evening.AddDays(1));
        SeriesMember joined = Member(3, "ある夜の番組", Evening.AddDays(2));
        SeriesMember nameless = Member(1, null, Evening.AddDays(9).AddHours(3));
        SeriesLinks links = SeriesLinks.SharingSound([[other.RecordingId, joined.RecordingId]]);

        IReadOnlyList<IReadOnlyList<SeriesMember>> groups = links.GroupByWork([first, rerun, other, joined, nameless], member => member);

        Assert.Equal([[first, rerun], [other, joined], [nameless]], groups);
    }

    [Fact(DisplayName = "BR-CD-027: for learning, works that share only words such as a season or a kind of programme stay apart, though each shares other words with the next")]
    public void WorksThatShareCommonWordsStayApart()
    {
        SeriesMember first = Member(1, "架空の物語 Season2", Evening);
        SeriesMember second = Member(2, "TVアニメ「べつの航海」Season2", Evening.AddDays(1));
        SeriesMember third = Member(3, "TVアニメ「さらに別の庭」", Evening.AddDays(2));

        IReadOnlyList<IReadOnlyList<SeriesMember>> groups = SeriesLinks.None.GroupByWork([first, second, third], member => member);

        Assert.Equal([[first], [second], [third]], groups);
    }

    [Fact(DisplayName = "BR-CD-011: two days of a daily programme kept under names that differ only in the subtitle are one series")]
    public void TwoDaysKeptUnderSubtitledNamesAreOneSeries()
    {
        SeriesMember monday = Daily(0, "架空の巻物の段").MemberAs(RecordingId.New());
        SeriesMember tuesday = Daily(1, "架空の手裏剣の段").MemberAs(RecordingId.New());

        Assert.Equal("アニメ 架空の忍者", monday.SeriesName);
        Assert.True(SeriesLinks.None.Link(monday, tuesday));
    }

    private static ProgrammeCopy Daily(int day, string subtitle)
    {
        DateTime starts = Evening.AddDays(day);
        string name = $"アニメ 架空の忍者「{subtitle}」";

        return new ProgrammeCopy(new NetworkId(1), new ServiceId(1), starts, starts.AddMinutes(10), starts.AddMinutes(-1), $"{name}[字]", [], [], null, AudioMode.Stereo, name);
    }

    private static bool OneEpisode(SeriesMember one, SeriesMember other)
    {
        Assert.Equal(one.IsOfTheSameEpisodeAs(other), other.IsOfTheSameEpisodeAs(one));

        return one.IsOfTheSameEpisodeAs(other);
    }

    private static SeriesMember Broadcast(int station, int service, string? series)
        => new(RecordingId.New(), new NetworkId(station), new ServiceId(service), series, Evening, Evening.AddSeconds(10), ProgrammeName: series);

    private static SeriesMember Member(int station, string? series, DateTime startedAt)
        => new(RecordingId.New(), new NetworkId(station), new ServiceId(station), series, startedAt);
}

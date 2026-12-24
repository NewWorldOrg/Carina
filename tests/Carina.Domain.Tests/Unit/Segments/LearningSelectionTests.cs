using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LearningSelectionTests
{
    private static readonly DateTime Monday = new(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "BR-CD-004: a round reads the newest recordings first, and of those started at once the one of the lower id")]
    public void TheNewestAreReadFirst()
    {
        LearningCandidate older = Candidate("架空の物語", 1);
        LearningCandidate newer = Candidate("べつの航海", 9);
        LearningCandidate[] atOnce = [.. new[] { Candidate("さらに別の庭", 4), Candidate("海の見える駅", 4, station: 2) }.OrderBy(candidate => candidate.Recording.RecordingId.Value)];

        Assert.Equal(Told(newer, atOnce[0], atOnce[1], older), LearningSelection.Choose([older, atOnce[1], newer, atOnce[0]]));
    }

    [Fact(DisplayName = "BR-CD-004: a round reads no more than a hundred and twenty hours, passing over what does not fit for what still does")]
    public void ARoundReadsNoMoreThanAHundredAndTwentyHours()
    {
        LearningCandidate newest = Candidate("架空の物語", 5, 100);
        LearningCandidate next = Candidate("べつの航海", 4, 15);
        LearningCandidate tooLong = Candidate("さらに別の庭", 3, 6);
        LearningCandidate fits = Candidate("海の見える駅", 2, 5);
        LearningCandidate nothingLeft = Candidate("遠い町の話", 1, 1);

        Assert.Equal(Told(newest, next, fits), LearningSelection.Choose([nothingLeft, fits, tooLong, next, newest]));
        Assert.Equal(TimeSpan.FromHours(120), LearningSelection.MostAtOnce);
    }

    [Fact(DisplayName = "BR-CD-004: a round reads the twelve newest recordings of a series at most, so that a long one leaves room for the others, and one without a series counts for itself")]
    public void ASeriesIsReadTwelveTimesAtMost()
    {
        LearningCandidate[] daily = [.. Enumerable.Range(10, 14).Select(day => Candidate("架空の物語", day))];
        LearningCandidate[] nameless = [.. Enumerable.Range(40, 14).Select(day => Candidate(null, day))];
        LearningCandidate oldest = Candidate("べつの航海", 1);

        Assert.Equal(
            Told([.. nameless.Reverse(), .. daily.Reverse().Take(LearningSelection.MostOfASeries), oldest]),
            LearningSelection.Choose([oldest, .. daily, .. nameless]));
        Assert.Equal(12, LearningSelection.MostOfASeries);
    }

    [Theory(DisplayName = "BR-CD-004: a recording left out for another of its broadcast, on the same service or the other one of its station, takes neither one of the twelve nor any of the hours")]
    [InlineData(1)]
    [InlineData(2)]
    public void ARecordingLeftOutTakesNoRoom(int service)
    {
        LearningCandidate[] daily = [.. Enumerable.Range(1, 12).Select(day => Candidate("架空の物語", day))];
        LearningCandidate[] again = [.. Enumerable.Range(1, 12).Select(day => Candidate("架空の物語", day, 0.4, service: service, begun: 30))];
        LearningCandidate whole = Candidate("べつの航海", 2, 70);
        LearningCandidate broken = Candidate("べつの航海", 2, 60, service: service, begun: 30);
        LearningCandidate next = Candidate("さらに別の庭", 1, 50);

        Assert.Equal(Told([.. daily.Reverse()]), LearningSelection.Choose([.. daily, .. again]));
        Assert.Equal(Told(whole, next), LearningSelection.Choose([broken, whole, next]));
    }

    [Fact(DisplayName = "BR-CD-004: of the recordings of one broadcast a round reads the one read through the furthest alone, and broadcasts at another start or on another station are read beside it")]
    public void ABroadcastIsReadOnce()
    {
        LearningCandidate whole = Candidate("架空の物語", 3, 0.5, begun: -60);
        LearningCandidate begunAgain = Candidate("架空の物語", 3, 0.4, begun: 300);
        LearningCandidate elsewhere = Candidate("架空の物語", 3, station: 2, begun: -90);
        LearningCandidate weekLater = Candidate("架空の物語", 10, begun: -60);
        LearningCandidate next = Candidate("架空の物語", 3, begun: 1800, starts: 1800);

        Assert.Equal(Told(weekLater, next, whole, elsewhere), LearningSelection.Choose([begunAgain, whole, elsewhere, weekLater, next]));
    }

    [Fact(DisplayName = "BR-CD-004: a broadcast recorded on two services of its station is one too, told by its start and its series, and of two read through as far the one started last is read")]
    public void ABroadcastOnTwoServicesIsReadOnce()
    {
        LearningCandidate main = Candidate("架空の物語", 3, begun: -60);
        LearningCandidate beside = Candidate("架空の物語", 3, service: 2, begun: -30);
        LearningCandidate another = Candidate("べつの航海", 3, service: 3, begun: -40);

        Assert.Equal(Told(beside, another), LearningSelection.Choose([main, another, beside]));
        Assert.Equal(Told(another, main), LearningSelection.Choose([main with { ReadThrough = TimeSpan.FromHours(0.6) }, another, beside]));
    }

    [Fact(DisplayName = "BR-CD-004: an episode broadcast again under its number is read once, and so is a broadcast whose name the guide changed between two recordings of it")]
    public void AnEpisodeBroadcastAgainIsReadOnce()
    {
        LearningCandidate first = Numbered(Candidate("架空の物語", 3, 0.6), 5);
        LearningCandidate rerun = Numbered(Candidate("架空の物語", 6, station: 2), 5);
        LearningCandidate next = Numbered(Candidate("架空の物語", 10), 6);
        LearningCandidate renamed = Candidate("架空の物語スペシャル", 3, 0.7, begun: 300);
        LearningCandidate beside = Candidate("架空の物語", 3, 0.65, service: 2, begun: 60);

        Assert.Equal(Told(next, first), LearningSelection.Choose([rerun, next, first]));
        Assert.Equal(Told(renamed), LearningSelection.Choose([beside, renamed, first]));
    }

    [Fact(DisplayName = "BR-CD-004: without a series, a start on one service is one broadcast, two services of a station broadcast two programmes, and without a start by the guide every recording is a broadcast of its own")]
    public void WhatIsNotKnownToBeOneBroadcastIsReadApart()
    {
        LearningCandidate[] nameless = [Candidate(null, 3, begun: -10), Candidate(null, 3, service: 2, begun: -20)];
        LearningCandidate begunAgain = Candidate(null, 3, 0.2, begun: 300);
        LearningCandidate[] unguided = [.. new[] { Candidate("架空の物語", 2, begun: -10), Candidate("架空の物語", 2, begun: -20) }.Select(Unguided)];

        Assert.Equal(Told([.. nameless, .. unguided]), LearningSelection.Choose([.. unguided, begunAgain, .. nameless]));
    }

    [Fact(DisplayName = "nothing is chosen from nothing, and the candidates are handed over")]
    public void NothingIsChosenFromNothing()
    {
        Assert.Empty(LearningSelection.Choose([]));
        Assert.Throws<ArgumentNullException>(() => LearningSelection.Choose(null!));
    }

    private static RecordingId[] Told(params LearningCandidate[] candidates) => [.. candidates.Select(candidate => candidate.Recording.RecordingId)];

    private static LearningCandidate Candidate(string? series, int day, double hours = 0.5, int station = 1, int service = 1, double begun = 0, double starts = 0)
        => new(
            new SeriesMember(RecordingId.New(), new NetworkId(station), new ServiceId(service), series, Monday.AddDays(day).AddSeconds(begun), Monday.AddDays(day).AddSeconds(starts), ProgrammeName: series),
            TimeSpan.FromHours(hours));

    private static LearningCandidate Numbered(LearningCandidate candidate, int episode)
        => candidate with { Recording = candidate.Recording with { Episode = new NumberedEpisode("架空の物語", episode) } };

    private static LearningCandidate Unguided(LearningCandidate candidate) => candidate with { Recording = candidate.Recording with { ProgrammeStartsAt = null } };
}

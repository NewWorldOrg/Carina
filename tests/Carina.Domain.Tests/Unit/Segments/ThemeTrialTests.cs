using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeModelTests;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeTrialTests
{
    private static readonly DateTime Midnight = new(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "BR-CD-029: a series' places are answered by a model that learned nothing from that series")]
    public void ASeriesIsAnsweredByTheOthers()
    {
        ThemeQuestion[] alike = [.. Weeks("架空の物語", 3), .. Weeks("べつの航海", 3)];
        ThemeQuestion[] unlike = [.. Weeks("架空の物語", 3), .. Weeks("べつの航海", 3, themeLevel: -1)];

        Assert.Equal(new ThemeFigures(6, 2, 1), Tried(alike));
        Assert.Equal(new ThemeFigures(0, 0, 0), Tried(unlike));
    }

    [Fact(DisplayName = "BR-CD-029: only the places the rules cannot decide without the other episodes are asked for")]
    public void PlacesDecidedByLengthAreNotAskedFor()
        => Assert.Equal(new ThemeFigures(3, 1, 1), Tried([.. Weeks("架空の物語", 3), .. Weeks("べつの航海", 3).Select(ByLength)]));

    [Fact(DisplayName = "BR-CD-029: a place for which no answer is given is neither right nor wrong")]
    public void APlaceWithoutAnAnswerIsNotWrong()
    {
        ThemeQuestion[] asked = Weeks("べつの航海", 4);
        asked[0] = asked[0] with { Candidates = [At(60, 140, -1), At(200, 280, -1)] };

        Assert.Equal(new ThemeFigures(3, 1, 1), Tried([.. Weeks("架空の物語", 3).Select(ByLength), .. asked]));
    }

    [Theory(DisplayName = "BR-CD-029: an answer given though the theme and all that lies in it are taken away counts against the right ones, as often as it is given among all the places the rules decided")]
    [InlineData(0, 1)]
    [InlineData(1, 4 / (4 + (4 * 1 / 12d)))]
    [InlineData(3, 4 / (4 + (4 * 3 / 12d)))]
    public void AnAnswerWithoutTheThemeIsWrong(int misled, double right)
    {
        ThemeQuestion[] others = [.. Weeks("べつの航海", 4).Select(ByLength)];

        foreach (int week in Enumerable.Range(0, misled))
        {
            others[week] = others[week] with { Candidates = [.. others[week].Candidates, At(300, 400, 1)] };
        }

        ThemeFigures figures = Tried([.. Weeks("架空の物語", 4), .. others, .. Weeks("さらに別の庭", 4).Select(ByLength)])!;

        Assert.Equal((4, 1), (figures.Right, figures.Series));
        Assert.Equal(right, figures.RightShare, ThemeTrial.ShareDigits);
    }

    [Fact(DisplayName = "BR-CD-029: the opening and the ending are counted apart")]
    public void TheKindsAreCountedApart()
    {
        ThemeQuestion[] endings = [.. Weeks("さらに別の庭", 2).Select(question => question with { Kind = SegmentKind.Ending, Decided = Place(75, 155) })];
        ThemeQuestion[] rightly = [.. Weeks("べつの航海", 4).Select(question => question with { Kind = SegmentKind.Ending })];
        ThemeQuestion[] openings = Weeks("架空の物語", 3);

        Assert.Equal(new LearningFigures(new ThemeFigures(3, 1, 1), new ThemeFigures(4, 1, 0.666666667)), ThemeTrial.Of([.. openings, .. endings, .. rightly], SeriesLinks.None)?.Figures);
    }

    [Theory(DisplayName = "BR-CD-029: an answer is right when it starts and ends within a second of what the rules decided, the sponsors' screen left out of both")]
    [InlineData(60, 140, true)]
    [InlineData(61, 140, true)]
    [InlineData(61.01, 140, false)]
    [InlineData(59, 139, true)]
    [InlineData(58.99, 140, false)]
    [InlineData(60, 141, true)]
    [InlineData(60, 141.01, false)]
    [InlineData(60, 150, false)]
    public void AnAnswerIsRightWithinASecond(double starts, double ends, bool right)
    {
        ThemeQuestion asked = Weeks("べつの航海", 1)[0];
        ThemeCandidate theme = asked.Candidates[0] with { Place = asked.Candidates[0].Place with { Starts = Seconds(starts), Ends = Seconds(ends), SlotEnds = Seconds(150) } };

        Assert.Equal(
            right ? new ThemeFigures(1, 1, 1) : new ThemeFigures(0, 0, 0),
            Tried([.. Weeks("架空の物語", 3).Select(ByLength), .. Weeks("さらに別の庭", 3).Select(ByLength), asked with { Candidates = [theme, asked.Candidates[1]] }]));
    }

    [Theory(DisplayName = "BR-CD-029: an answer that takes in the sponsors' screen the rules left out is not right")]
    [InlineData(140, true)]
    [InlineData(150, false)]
    public void AnAnswerWithTheSponsorsIsNotRight(double ends, bool right)
    {
        ThemeQuestion asked = Weeks("べつの航海", 1)[0];
        ThemeCandidate theme = asked.Candidates[0] with { Place = Place(60, ends) with { SlotEnds = Seconds(150) } };
        ThemeQuestion sponsored = asked with { Candidates = [theme, asked.Candidates[1]], Decided = Place(60, 140) with { SlotEnds = Seconds(150) } };

        Assert.Equal(right ? new ThemeFigures(1, 1, 1) : new ThemeFigures(0, 0, 0), Tried([.. Weeks("架空の物語", 3).Select(ByLength), .. Weeks("さらに別の庭", 3).Select(ByLength), sponsored]));
    }

    [Fact(DisplayName = "BR-CD-029: a series counts for four places at most, and its share of right answers is that of all its places")]
    public void ASeriesCountsForFourPlaces()
    {
        ThemeQuestion[] half = Weeks("べつの航海", 12);

        foreach (int week in Enumerable.Range(0, 6))
        {
            half[week] = half[week] with { Decided = Place(75, 155) };
        }

        Assert.Equal(new ThemeFigures(4, 1, 0.5), Tried([.. Weeks("架空の物語", 3).Select(ByLength), .. half]));
        Assert.Equal(new ThemeFigures(4 + 2, 2, 0.666666667), Tried([.. Weeks("架空の物語", 3).Select(ByLength), .. half, .. Weeks("さらに別の庭", 2)]));
    }

    [Fact(DisplayName = "BR-CD-029: recordings of one name are one series, whatever station and hour they were broadcast at")]
    public void OneNameIsOneSeries()
    {
        ThemeQuestion[] rerun = [.. Weeks("二十周年企画 架空の物語 傑作選", 2).Select(question => question with { Recording = question.Recording with { ServiceId = new ServiceId(9), StartedAt = question.Recording.StartedAt.AddHours(8) } })];

        Assert.Equal(new ThemeFigures(4, 1, 1), Tried([.. Weeks("架空の物語", 2), .. rerun, .. Weeks("べつの航海", 3).Select(ByLength)]));
    }

    [Fact(DisplayName = "BR-CD-029: nine right answers of ten are nine tenths, however many places each series has")]
    public void NineRightOfTenAreNineTenths()
    {
        ThemeFigures figures = Tried([.. Asked("架空の物語", 11, 9, 8), .. Asked("べつの航海", 11, 11, 10), .. Asked("さらに別の庭", 10, 10, 9)])!;

        Assert.Equal(new ThemeFigures(12, 3, 0.9), figures);
        Assert.True(figures.AreEnough);
    }

    [Fact(DisplayName = "BR-CD-029: a kind none of whose places could be tried has no figures: none that was decided by other episodes, or none in a series with another to learn from")]
    public void AKindWithNothingToTryHasNoFigures()
    {
        Assert.Null(Tried(Weeks("架空の物語", 5)));
        Assert.Null(Tried([.. Weeks("架空の物語", 3).Select(ByLength), .. Weeks("べつの航海", 3).Select(ByLength)]));
        Assert.Null(ThemeTrial.Of([.. Weeks("架空の物語", 3), .. Weeks("べつの航海", 3)], SeriesLinks.None)!.Figures.Ending);
    }

    [Fact(DisplayName = "BR-CD-029: without an example nothing is learned")]
    public void NothingIsLearnedWithoutAnExample()
    {
        Assert.Null(ThemeTrial.Of([], SeriesLinks.None));
        Assert.Null(ThemeTrial.Of([.. Weeks("架空の物語", 3).Select(question => question with { Decided = null })], SeriesLinks.None));
        Assert.Throws<ArgumentNullException>(() => ThemeTrial.Of(null!, SeriesLinks.None));
        Assert.Throws<ArgumentNullException>(() => ThemeTrial.Of([], null!));
    }

    [Fact(DisplayName = "BR-CD-028, BR-CD-029: the model learned knows every series, each weighing four at most")]
    public void TheModelLearnsFromEverySeries()
    {
        ThemeQuestion[] many = Weeks("架空の物語", 9);
        ThemeQuestion[] few = Weeks("べつの航海", 2);
        ThemeModel expected = ThemeLearning.Fit(
        [
            .. ThemeExamples.Balanced([.. many.SelectMany(ThemeExamples.Of)]),
            .. ThemeExamples.Balanced([.. few.SelectMany(ThemeExamples.Of)]),
        ]);

        Assert.Equal(expected.Weights, ThemeTrial.Of([.. many, .. few], SeriesLinks.None)!.Model.Weights);
    }

    private static ThemeFigures? Tried(IReadOnlyList<ThemeQuestion> questions) => ThemeTrial.Of(questions, SeriesLinks.None)?.Figures.Opening;

    private static ThemeQuestion ByLength(ThemeQuestion question) => question with { IsDecidedByOtherEpisodes = false };

    private static ThemeQuestion[] Asked(string series, int places, int answered, int right)
    {
        ThemeQuestion[] asked = Weeks(series, places);

        for (int week = right; week < answered; week++)
        {
            asked[week] = asked[week] with { Decided = Place(75, 155) };
        }

        for (int week = answered; week < places; week++)
        {
            asked[week] = asked[week] with { Candidates = [At(60, 140, -1), At(200, 280, -1)] };
        }

        return asked;
    }

    internal static ThemeQuestion[] Weeks(string series, int weeks, double themeLevel = 1)
        =>
        [
            .. Enumerable.Range(0, weeks).Select(week => new ThemeQuestion(
                new SeriesMember(RecordingId.New(), new NetworkId(1), new ServiceId(1), series, Midnight.AddDays(7 * week)),
                SegmentKind.Opening,
                [At(60, 140, themeLevel), At(200, 280, -themeLevel)])
            {
                Decided = Place(60, 140),
                IsDecidedByOtherEpisodes = true,
            }),
        ];

    private static ThemePlace Place(double starts, double ends) => new(SegmentKind.Opening, Seconds(starts), Seconds(ends));

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}

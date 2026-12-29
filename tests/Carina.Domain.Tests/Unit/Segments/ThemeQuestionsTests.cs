using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeQuestionsTests
{
    private static readonly DateTime Midnight = new(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);

    private static readonly SeriesMember Recording = new(RecordingId.New(), new NetworkId(1), new ServiceId(1), "架空の物語", Midnight);

    [Fact(DisplayName = "BR-CD-027: a recording asks for its opening and its ending, each with its own candidates and what the rules decided")]
    public void ARecordingAsksForBothThemes()
    {
        IReadOnlyList<ThemeQuestion> asked = Asked(Readings.Seen(60, 150, 1600, 1700), Context());

        Assert.Equal([SegmentKind.Opening, SegmentKind.Ending], asked.Select(question => question.Kind));
        Assert.All(asked, question => Assert.Same(Recording, question.Recording));
        Assert.All(asked, question => Assert.All(question.Candidates, candidate => Assert.Equal(question.Kind, candidate.Place.Kind)));
        Assert.Equal([(SegmentKind.Opening, 60d, 150d)], Told([asked[0].Decided!]));
        Assert.Equal([(SegmentKind.Ending, 1600d, 1700d)], Told([Assert.Single(asked[1].Candidates).Place]));
        Assert.Null(asked[1].Decided);
    }

    [Fact(DisplayName = "BR-CD-029: a theme is decided by other episodes when the rules would not decide it without their songs and their pictures")]
    public void AThemeIsDecidedByOtherEpisodes()
    {
        SegmentContext heard = Context([Song(61, 149), Song(1601, 1699, SegmentKind.Ending)]).ShownElsewhere((58, 152), (1598, 1702));
        IReadOnlyList<ThemeQuestion> asked = Asked(Readings.Seen(60, 150, 1600, 1700), heard);

        Assert.Equal([(true, false), (true, true)], asked.Select(question => (question.Decided is not null, question.IsDecidedByOtherEpisodes)));
        Assert.All(Asked(Readings.Seen(60, 150), Context()), question => Assert.False(question.IsDecidedByOtherEpisodes));
    }

    [Fact(DisplayName = "BR-CD-027, BR-CD-030: what the rules decided is asked for whole, this episode's own voice in it included")]
    public void WhatTheRulesDecidedIsAskedForWhole()
    {
        ThemePlace decided = Asked(Readings.Seen(60, 130).Talking(62, 77, 20), Context().ShownElsewhere((60, 130)))[0].Decided!;

        Assert.Equal((60, 130), (Math.Round(decided.Starts.TotalSeconds), Math.Round(decided.Ends.TotalSeconds)));
        Assert.Single(decided.Voices);
    }

    [Fact(DisplayName = "BR-CD-027, BR-CD-029: the candidates are those found without knowing the other episodes, so a theme then taken for an advert has none")]
    public void TheCandidatesAreFoundWithoutTheOtherEpisodes()
    {
        SyntheticReadings readings = Readings
            .Silent(30, 45, 60, 135)
            .Corners(SyntheticCorners.Drawn((int)ThemeScenes.Length, SyntheticCorners.TopRight, second => second is < 30 or >= 135, 1));
        ThemeQuestion asked = Asked(readings, Context([Song(61, 134)]).ShownElsewhere((58, 137)))[0];

        Assert.Equal([(SegmentKind.Opening, 60d, 135d)], Told([asked.Decided!]));
        Assert.True(asked.IsDecidedByOtherEpisodes);
        Assert.Empty(asked.Candidates);
    }

    [Fact(DisplayName = "BR-CD-038: what the captions decided teaches nothing: the questions are those of a recording without caption lines")]
    public void WhatTheCaptionsDecidedTeachesNothing()
    {
        SyntheticReadings readings = Readings.Seen(1600, 1700).Changing(60, 90).Changing(100, 90).WithoutTheLogo(second => second is >= 60 and < 100);
        IReadOnlyList<ThemeQuestion> without = Asked(readings, Context());
        IReadOnlyList<ThemeQuestion> with = Asked(readings.Singing((60, 100)), Context());

        Assert.Equal([(SegmentKind.Opening, 60d, 100d)], Told(RuledRecording.Of(readings.Evidence(), Context()).Themes));
        Assert.All(with, question => Assert.Equal((null, false), (question.Decided, question.IsDecidedByOtherEpisodes)));
        Assert.Equal([true, false], with.Select(question => question.IsDecidedByCaptions));
        Assert.All(without, question => Assert.False(question.IsDecidedByCaptions));
        Assert.Equal(without.Select(question => question.Candidates.Select(candidate => candidate.Place)), with.Select(question => question.Candidates.Select(candidate => candidate.Place)));
    }

    [Theory(DisplayName = "BR-CD-038, BR-CD-027: what the viewers did to a theme the captions decided teaches nothing, as with a theme of the other rules, and what they did to the other theme still does")]
    [InlineData(ViewerActionKind.Skipped, ViewedThemes.SkippedWeight)]
    [InlineData(ViewerActionKind.Dismissed, ViewedThemes.DismissedWeight)]
    public void WhatWasDoneToAThemeOfTheCaptionsTeachesNothing(ViewerActionKind action, double weight)
    {
        SyntheticReadings readings = Readings.Seen(1600, 1700).WithoutTheLogo(second => second is >= 1600 and < 1700);
        ViewerAction press = new(Midnight, action, SegmentKind.Ending, TimeSpan.FromSeconds(1603), TimeSpan.FromSeconds(1700), 1);

        Assert.Equal([weight], Taught(readings));
        Assert.Empty(Taught(readings.Singing((1600, 1700))));
        Assert.Equal([weight], Taught(readings.Changing(60, 90).Changing(100, 90).WithoutTheLogo(second => second is >= 60 and < 100).Singing((60, 100))));

        double[] Taught(SyntheticReadings seen)
            => [.. ThemeQuestions.Of(Recording, seen.Evidence(), Context(), [press], []).SelectMany(ThemeExamples.Of).Select(example => example.Weight)];
    }

    [Fact(DisplayName = "BR-CD-038, BR-CD-029: a theme other episodes decide counts as theirs though the captions alone would decide it")]
    public void AThemeOfOtherEpisodesStaysTheirs()
    {
        ThemeQuestion asked = Asked(CaptionScenes.Sung((60, 100)), Context().ShownElsewhere((60, 100)))[0];

        Assert.Equal((false, true), (asked.Decided?.IsByCaption, asked.IsDecidedByOtherEpisodes));
    }

    [Theory(DisplayName = "BR-CD-024: only a recording whose first genre is anime asks")]
    [InlineData(new[] { 7 }, true)]
    [InlineData(new[] { 7, 3 }, true)]
    [InlineData(new[] { 3, 7 }, false)]
    [InlineData(new[] { 3 }, false)]
    [InlineData(new int[0], false)]
    public void OnlyAnimeAsks(int[] kinds, bool asks)
        => Assert.Equal(asks ? 2 : 0, Asked(Readings.Seen(60, 150), Context(genres: [.. kinds.Select(kind => new ProgrammeGenre(kind, 0))])).Count);

    [Fact(DisplayName = "BR-CD-027: what the viewers did is kept with the theme they did it to")]
    public void WhatTheViewersDidIsKeptWithTheTheme()
    {
        ViewerAction skip = new(Midnight, ViewerActionKind.Skipped, SegmentKind.Ending, TimeSpan.FromSeconds(1603), TimeSpan.FromSeconds(1700), 1);
        ViewerSeek seek = new(Midnight, SeekAction.Forward, SeekMeans.Bar, TimeSpan.FromSeconds(62), TimeSpan.FromSeconds(158));
        IReadOnlyList<ThemeQuestion> asked = ThemeQuestions.Of(Recording, Readings.Seen(60, 160, 1600, 1700).Evidence(), Context(), [skip], [seek]);

        Assert.Equal([ViewedThemes.SoughtWeight, ViewedThemes.SkippedWeight], asked.Select(question => Assert.Single(question.Viewed).Weight));
    }

    [Fact(DisplayName = "nothing is asked without a recording, its readings, its context and what the viewers did")]
    public void NothingIsAskedWithoutWhatItReads()
    {
        SegmentEvidence evidence = Readings.Evidence();

        Assert.Throws<ArgumentNullException>(() => ThemeQuestions.Of(null!, evidence, Context(), [], []));
        Assert.Throws<ArgumentNullException>(() => ThemeQuestions.Of(Recording, null!, Context(), [], []));
        Assert.Throws<ArgumentNullException>(() => ThemeQuestions.Of(Recording, evidence, null!, [], []));
        Assert.Throws<ArgumentNullException>(() => ThemeQuestions.Of(Recording, evidence, Context(), null!, []));
        Assert.Throws<ArgumentNullException>(() => ThemeQuestions.Of(Recording, evidence, Context(), [], null!));
    }

    private static IReadOnlyList<ThemeQuestion> Asked(SyntheticReadings readings, SegmentContext context) => ThemeQuestions.Of(Recording, readings.Evidence(), context, [], []);
}

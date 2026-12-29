using Carina.Domain.Programmes;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LearnedThemesTests
{
    private const SegmentKind Opening = SegmentKind.Opening;

    private const SegmentKind Ending = SegmentKind.Ending;

    [Fact(DisplayName = "BR-CD-029: a theme the rules did not find is where the model says, told with its chance and never as surely as the rules")]
    public void ThemesTheRulesDidNotFindAreLearned()
    {
        SyntheticReadings readings = Readings.Seen(60, 150, 1600, 1700);

        Assert.Equal([(Ending, 1600d, 1700d, 0.881)], Learned(readings, Likely(2)));
        Assert.Equal([(Ending, 1600d, 1700d, 0.99)], Learned(readings, Likely(9)));
        Assert.Equal([(Opening, 60d, 160d, 0.881), (Ending, 1600d, 1700d, 0.881)], Learned(Readings.Seen(60, 160, 1600, 1700), Likely(2)));
    }

    [Theory(DisplayName = "BR-CD-029: an answer less likely than as likely as not is no theme")]
    [InlineData(0, true)]
    [InlineData(-0.01, false)]
    public void AnUnlikelyAnswerIsNoTheme(double score, bool found)
        => Assert.Equal(found ? [(Ending, 1600d, 1700d, 0.5)] : [], Learned(Readings.Seen(1600, 1700), Likely(score)));

    [Theory(DisplayName = "BR-CD-024: only a recording whose first genre is anime is answered for")]
    [InlineData(new[] { 7, 3 }, true)]
    [InlineData(new[] { 3, 7 }, false)]
    [InlineData(new int[0], false)]
    public void OnlyAnimeIsAnsweredFor(int[] kinds, bool answered)
        => Assert.Equal(answered ? 1 : 0, Learned(Readings.Seen(1600, 1700), Likely(2), Context(genres: [.. kinds.Select(kind => new ProgrammeGenre(kind, 0))])).Length);

    [Fact(DisplayName = "BR-CD-024: of two places of 90 seconds, which the rules leave undecided, the model may tell which is the theme")]
    public void TheModelTellsWhichOfTwoPlacesIsTheTheme()
    {
        SyntheticReadings readings = Readings.Seen(60, 150, 200).Hushed(290, 1.5);

        Assert.Empty(RuledRecording.Of(readings.Evidence(), Context()).Themes);
        Assert.Empty(Learned(readings, ThemeModelTests.Model(0)));
        Assert.Equal([(Opening, 200d, 290d, 0.99)], Learned(readings, ThemeModelTests.Model((ThemeClue.TailLength, 10))));
    }

    [Theory(DisplayName = "BR-CD-029: only the kinds whose answers were found right often enough are answered for")]
    [InlineData(new[] { Opening }, new[] { Opening })]
    [InlineData(new[] { Ending }, new[] { Ending })]
    [InlineData(new[] { Opening, Ending }, new[] { Opening, Ending })]
    public void OnlyTheKindsAdoptedAreAnsweredFor(SegmentKind[] adopted, SegmentKind[] answered)
        => Assert.Equal(answered, Learned(Readings.Seen(60, 160, 1600, 1700), Likely(2), kinds: adopted).Select(place => place.Kind));

    [Fact(DisplayName = "BR-CD-029: a learned ending that starts before the opening ends is no theme, and an opening the rules decided stays")]
    public void ALearnedEndingBeforeTheOpeningEndsIsNoTheme()
    {
        ThemeModel shortHeadLongTail = ThemeModelTests.Model(20, (ThemeClue.HeadLength, -10), (ThemeClue.TailLength, 10));

        Assert.Equal([(Opening, 10d, 100d, 1d), (Ending, 160d, 260d, 0.881)], All(Readings.Seen(10, 100, 160, 260), Likely(2)));
        Assert.Equal([(Opening, 60d, 150d, 1d)], All(Readings.Seen(60, 250).Hushed(150, 1.5).Hushed(140, 0.4), shortHeadLongTail));
        Assert.Equal([(Opening, 40d, 140d, 0.99), (Ending, 140d, 255d, 0.99)], All(Readings.Seen(40, 255).Hushed(140, 1), shortHeadLongTail));
        Assert.Empty(All(Readings.Seen(40, 255).Hushed(140, 1.5).Hushed(160, 1.9), shortHeadLongTail));
    }

    [Fact(DisplayName = "BR-CD-029: a learned theme ends where the sponsors' screen starts, and its edges are those of the adverts beside it")]
    public void ALearnedThemeKeepsToItsEdges()
    {
        Assert.Equal([(Ending, 1600d, 1700d, 0.881)], Learned(Readings.Seen(1600, 1710).Sponsored(1700), Likely(2)));
        Assert.Equal([(Ending, 1600d, 1700.8, 0.937)], Learned(Readings.Seen(1600, 1700).Silent(1700.8, 1715.8, 1730.8), Likely(2)));
    }

    [Fact(DisplayName = "BR-CD-038: the model is not asked for a theme the captions decided, and is asked when what they found is too short between its voices")]
    public void AThemeOfTheCaptionsIsNotLearned()
    {
        SyntheticReadings readings = Readings.Seen(1600, 1700).Filmed((1730, 1770));

        Assert.Empty(Learned(readings.Singing((1730, 1770)), Likely(2)));
        Assert.Equal(
            [(Ending, 1600d, 1700d, 0.881)],
            Learned(readings.Saying((0, CaptionScenes.Nothing), (1730, CaptionScenes.Marks), (1738, CaptionScenes.Nothing), (1741, CaptionScenes.Marks), (1749, CaptionScenes.Nothing)), Likely(2)));
    }

    [Fact(DisplayName = "nothing is learned without readings, a context, what the rules decided and a model")]
    public void NothingIsLearnedWithoutWhatItReads()
    {
        SegmentEvidence evidence = Readings.Evidence();
        RuledRecording ruled = RuledRecording.Of(evidence, Context());

        AdoptedModel adopted = new(Likely(2), LearnedThemes.Kinds);

        Assert.Throws<ArgumentNullException>(() => LearnedThemes.Of(null!, Context(), ruled, adopted));
        Assert.Throws<ArgumentNullException>(() => LearnedThemes.Of(evidence, null!, ruled, adopted));
        Assert.Throws<ArgumentNullException>(() => LearnedThemes.Of(evidence, Context(), null!, adopted));
        Assert.Throws<ArgumentNullException>(() => LearnedThemes.Of(evidence, Context(), ruled, null!));
    }

    private static ThemeModel Likely(double score) => ThemeModelTests.Model(score);

    private static (SegmentKind Kind, double Starts, double Ends, double Chance)[] Learned(SyntheticReadings readings, ThemeModel model, SegmentContext? context = null, IReadOnlyList<SegmentKind>? kinds = null)
    {
        SegmentEvidence evidence = readings.Evidence();
        SegmentContext around = context ?? Context();

        return Told(LearnedThemes.Of(evidence, around, RuledRecording.Of(evidence, around), new AdoptedModel(model, kinds ?? LearnedThemes.Kinds)));
    }

    private static (SegmentKind Kind, double Starts, double Ends, double Chance)[] All(SyntheticReadings readings, ThemeModel model)
    {
        SegmentEvidence evidence = readings.Evidence();
        SegmentContext minutes = Context(starts: 0, ends: 300);
        RuledRecording ruled = RuledRecording.Of(evidence, minutes);

        return Told([.. ruled.Themes, .. LearnedThemes.Of(evidence, minutes, ruled, new AdoptedModel(model, LearnedThemes.Kinds))]);
    }

    private static (SegmentKind Kind, double Starts, double Ends, double Chance)[] Told(IReadOnlyList<ThemePlace> places)
        => [.. ThemeScenes.Told(places).Zip(places, (told, place) => (told.Kind, told.Starts, told.Ends, Math.Round(place.Chance, 3)))];
}

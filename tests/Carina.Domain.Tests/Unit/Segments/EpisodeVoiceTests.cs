using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class EpisodeVoiceTests
{
    private const double Starts = 60;

    private const double Ends = 110;

    private const int Narrator = 20;

    private const int AnotherNarrator = 21;

    private static SyntheticReadings Here => new(200, framesASecond: FramesASecond);

    [Fact(DisplayName = "BR-CD-030: what somebody says over the theme in this episode alone is told from its first second to its last, and in an episode without a voice nothing is")]
    public void TheVoiceOfThisEpisodeIsTold()
    {
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Another());
        AssertHeard([], Here, Another());
        AssertHeard([], Here.Moving(Starts, Ends), Another());
    }

    [Fact(DisplayName = "BR-CD-030: another episode's own words over the theme at the same time do not hide this episode's")]
    public void EveryEpisodeMayHaveItsOwnWords()
        => AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Another(spoken: readings => readings.Talking(62, 77, AnotherNarrator)), Another(spoken: readings => readings.Talking(62, 75, AnotherNarrator + 1)));

    [Fact(DisplayName = "BR-CD-030: words that one of the other episodes has too are the theme's")]
    public void WordsSaidInAnotherEpisodeTooAreTheThemes()
    {
        AssertHeard([], Here.Talking(62, 77, Narrator), Another(), Another(spoken: readings => readings.Talking(62, 77, Narrator)));
        AssertHeard([(70, 77)], Here.Talking(62, 77, Narrator), Another(), Another(spoken: readings => readings.Talking(62, 70, Narrator)));
    }

    [Fact(DisplayName = "BR-CD-030: a sound that differs and keeps its level, as music mixed another way does, is no voice")]
    public void ASoundThatKeepsItsLevelIsNoVoice() => AssertHeard([], Here.Sounding(62, 77, Narrator), Another());

    [Theory(DisplayName = "BR-CD-030: a voice moves the level by 2 dB or more within a second")]
    [InlineData(40, 48, true)]
    [InlineData(40, 47, false)]
    [InlineData(138, 140, false)]
    [InlineData(132, 140, true)]
    [InlineData(133, 180, false)]
    public void AVoiceMovesTheLevel(byte louder, byte quieter, bool heard)
        => AssertHeard(heard ? [(62, 77)] : [], Here.Sounding(62, 77, Narrator).Moving(62, 77, louder, quieter), Another());

    [Theory(DisplayName = "BR-CD-030: a second differs when more than a quarter of the bits of its fingerprints do")]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public void ASecondDiffersByMoreThanAQuarterOfItsBits(int bits, bool heard)
        => AssertHeard(heard ? [(62, 77)] : [], Here.Moving(62, 77).Disturbed(62, 77, bits), Another());

    [Fact(DisplayName = "BR-CD-030: a single second that differs is no voice, and two are")]
    public void ASingleSecondIsNoVoice()
    {
        AssertHeard([], Here.Talking(62, 63, Narrator), Another());
        AssertHeard([(62, 64)], Here.Talking(62, 64, Narrator), Another());
        AssertHeard([], Here.Talking(62, 63, Narrator).Talking(67, 68, Narrator), Another());
        AssertHeard([(62, 67)], Here.Talking(62, 63, Narrator).Talking(66, 67, Narrator), Another());
    }

    [Fact(DisplayName = "BR-CD-030: a pause of three seconds belongs to the voice, and one of four parts it in two")]
    public void AShortPauseBelongsToTheVoice()
    {
        AssertHeard([(62, 77)], Here.Talking(62, 67, Narrator).Talking(70, 77, Narrator), Another());
        AssertHeard([(62, 67), (71, 77)], Here.Talking(62, 67, Narrator).Talking(71, 77, Narrator), Another());
    }

    [Theory(DisplayName = "BR-CD-030: the other episode's sound may run up to a second before or after its pictures")]
    [InlineData(0.3)]
    [InlineData(-0.96)]
    [InlineData(0.98)]
    public void TheSoundMayRunBesideThePictures(double late)
    {
        AssertHeard([], Here.Moving(Starts, Ends), Late(late));
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Late(late));

        static EpisodeShowing Late(double late) => Another(spoken: readings => readings.Sounding(0, 200, AnotherFilm).Sounding(Starts + late, Ends + late, 0, Starts));
    }

    [Fact(DisplayName = "BR-CD-030: the other episode's sound is read where its pictures are, however much later that is")]
    public void TheSoundIsReadWhereThePicturesAre()
    {
        AssertHeard([], Here.Moving(Starts, Ends), Another(45));
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Another(-37.4));
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Another(-Starts));
    }

    [Fact(DisplayName = "BR-CD-030: with another sound throughout, the whole theme is this episode's own")]
    public void AnotherSoundThroughoutIsThisEpisodesOwn() => AssertHeard([(60, 110)], Here.Talking(Starts, Ends, Narrator), Another());

    [Fact(DisplayName = "BR-CD-030: what was lost in the reception, here or in the other episode, tells of no voice, unless an episode that kept it does")]
    public void WhatWasLostTellsNothing()
    {
        AssertHeard([(62, 70)], Here.Talking(62, 77, Narrator).Unseen(70.5, 90), Another());
        AssertHeard([(62, 70)], Here.Talking(62, 77, Narrator), Another(spoken: readings => readings.Unseen(70.5, 90)));
        AssertHeard([(62, 70)], Here.Talking(62, 77, Narrator), Another(45, readings => readings.Unseen(115.5, 135)));
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Another(spoken: readings => readings.Unseen(70.5, 90)), Another());
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator).Unseen(0, 1), Another(spoken: readings => readings.Unseen(55, 61.5)));
    }

    [Fact(DisplayName = "BR-CD-030: an episode whose sound was not kept, or not over the theme, tells of no voice")]
    public void AnEpisodeWithoutItsSoundTellsNothing()
    {
        AssertHeard([], Here.Talking(62, 77, Narrator), Kept(0));
        AssertHeard([(62, 77)], Here.Talking(62, 77, Narrator), Kept(0), Another());
        AssertHeard([(62, 70)], Here.Talking(62, 77, Narrator), Kept(70));
        AssertHeard([], Here.Talking(62, 77, Narrator));

        static EpisodeShowing Kept(double seconds)
        {
            EpisodeShowing another = Another();

            return another with { Episode = another.Episode with { Fingerprints = another.Episode.Fingerprints[..SegmentMatcher.FrameAt(TimeSpan.FromSeconds(seconds))] } };
        }
    }

    [Fact(DisplayName = "BR-CD-030: where this episode's sound or its level was not kept, no voice is told")]
    public void WithoutThisEpisodesSoundNoVoiceIsTold()
    {
        SegmentEvidence whole = Here.Talking(62, 77, Narrator).Evidence();
        ReadOnlySpan<byte> level = whole.Loudness[..(int)(TimeSpan.FromSeconds(70) / SegmentEvidence.LoudnessStep)];
        ReadOnlySpan<uint> sound = whole.Fingerprints[..SegmentMatcher.FrameAt(TimeSpan.FromSeconds(70))];

        Assert.All(
            [SegmentEvidence.Of(whole.Length, level, whole.Fingerprints, [], [], [], [], []), SegmentEvidence.Of(whole.Length, whole.Loudness, sound, [], [], [], [], [])],
            cut => Assert.Equal((62, 70), Assert.Single(EpisodeVoice.In(cut, Theme, [Another()]).Select(voice => (voice.Starts.TotalSeconds, voice.Ends.TotalSeconds)))));
    }

    [Fact(DisplayName = "BR-CD-030: no voice is told without readings, a theme or episodes")]
    public void NoVoiceIsToldWithoutWhatItReads()
    {
        Assert.Throws<ArgumentNullException>(() => EpisodeVoice.In(null!, Theme, []));
        Assert.Throws<ArgumentNullException>(() => EpisodeVoice.In(Here.Evidence(), null!, []));
        Assert.Throws<ArgumentNullException>(() => EpisodeVoice.In(Here.Evidence(), Theme, null!));
    }

    private static ThemePlace Theme => new(SegmentKind.Opening, TimeSpan.FromSeconds(Starts), TimeSpan.FromSeconds(Ends));

    private static EpisodeShowing Another(double later = 0, Func<SyntheticReadings, SyntheticReadings>? spoken = null)
    {
        SyntheticReadings readings = Here.Showing(0, 200, AnotherFilm).ShowingAsHere(Starts, Ends, later);

        return new EpisodeShowing(Recorded(spoken is null ? readings : spoken(readings)), new FilmInBoth(Theme.Starts, Theme.Ends, TimeSpan.FromSeconds(later), 50, 50));
    }

    private static void AssertHeard((double From, double To)[] told, SyntheticReadings here, params EpisodeShowing[] others)
        => Assert.Equal(told, EpisodeVoice.In(here.Evidence(), Theme, others).Select(voice => (voice.Starts.TotalSeconds, voice.Ends.TotalSeconds)));
}

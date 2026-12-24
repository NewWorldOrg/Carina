using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeScenes;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class ThemeClueTests
{
    private const double Starts = 60;

    private const double Ends = 160;

    private static SyntheticReadings Song => Readings.Seen(Starts, Ends);

    [Fact(DisplayName = "BR-CD-025: a stretch that sounds as the programme does tells nothing by its loudness, its channels or its captions")]
    public void AStretchLikeTheProgrammeTellsNothing()
    {
        IReadOnlyList<double> clues = Clues(Song);

        Assert.Equal(0, Told(clues, ThemeClue.SoftShare));
        Assert.Equal(0, Told(clues, ThemeClue.Level));
        Assert.Equal(0, Told(clues, ThemeClue.Likeness));
        Assert.Equal(0, Told(clues, ThemeClue.CaptionShare));
        Assert.Equal(0, Told(clues, ThemeClue.Unevenness));
    }

    [Theory(DisplayName = "BR-CD-025: the share of the time that is more than 15 dB below the programme's median is told against the programme's own share")]
    [InlineData(70, 0)]
    [InlineData(71, 0.237)]
    public void SoftSoundIsToldAgainstTheProgrammesOwn(byte level, double told)
        => Assert.Equal(told, Told(Clues(Song.Quiet(100, 125, level)), ThemeClue.SoftShare));

    [Fact(DisplayName = "BR-CD-025: a programme that is soft half of the time makes soft sound tell less")]
    public void TheProgrammesOwnShareIsTakenOff()
    {
        SyntheticReadings readings = Song;

        for (double at = 200; at < 1780; at += 4)
        {
            readings.Quiet(at, at + 1, 80);
        }

        Assert.Equal(-0.222, Told(Clues(readings), ThemeClue.SoftShare));
    }

    [Fact(DisplayName = "BR-CD-025: the median loudness is told against the programme's median")]
    public void TheMedianIsToldAgainstTheProgrammes()
        => Assert.Equal(5, Told(Clues(Song.Quiet(60.2, 159.8, 30)), ThemeClue.Level));

    [Fact(DisplayName = "BR-CD-025: how alike the two channels are is told against the programme's median")]
    public void TheChannelsAreToldAgainstTheProgrammes()
        => Assert.Equal(-0.4, Told(Clues(Song.Channels(60, 160, 150)), ThemeClue.Likeness), 2);

    [Fact(DisplayName = "BR-CD-025: channels that were not measured tell nothing")]
    public void UnmeasuredChannelsTellNothing()
    {
        Assert.Equal(0, Told(Clues(Song.Channels(60, 160, ChannelDifference.Unmeasured)), ThemeClue.Likeness));
        Assert.Equal(0, Told(Clues(Song.Channels(0, 1800, ChannelDifference.Unmeasured).Channels(60, 160, 150)), ThemeClue.Likeness), 6);
    }

    [Fact(DisplayName = "BR-CD-025: the captions are told by the share of the whole seconds in which they show")]
    public void TheCaptionsAreToldByTheirShare()
        => Assert.Equal(0.25, Told(Clues(Song.Captioned(second => second is >= 60 and < 85 or 160)), ThemeClue.CaptionShare));

    [Fact(DisplayName = "BR-CD-025: a second the stretch only holds a part of is not looked at for captions")]
    public void APartOfASecondIsNotLookedAtForCaptions()
        => Assert.Equal(0, Told(Clues(Readings.Seen(60.4, 160.4).Captioned(second => second is 60 or 160)), ThemeClue.CaptionShare));

    [Theory(DisplayName = "BR-CD-025: a change of the picture in a quiet place is told by 1")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AChangeOfThePictureIsToldByOne(bool head, bool tail)
    {
        SyntheticReadings readings = Readings.QuietAround(Starts, 0.4, SyntheticReadings.Hushed).QuietAround(Ends, 0.4, SyntheticReadings.Hushed);

        IReadOnlyList<double> clues = Clues(readings.Cut(Starts, head ? 0.9 : 0).Cut(Ends, tail ? 0.9 : 0));

        Assert.Equal(head ? 1 : 0, Told(clues, ThemeClue.HeadChange));
        Assert.Equal(tail ? 1 : 0, Told(clues, ThemeClue.TailChange));
    }

    [Theory(DisplayName = "BR-CD-025: the length of a quiet place is told in seconds, up to 2")]
    [InlineData(0.4, 0.4)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    public void TheLengthOfAQuietPlaceIsTold(double lasting, double told)
    {
        Assert.Equal(told, Told(Clues(Readings.QuietAround(Starts, lasting, SyntheticReadings.Hushed).Cut(Starts, 0.9).Seen(Ends)), ThemeClue.HeadLength), 6);
        Assert.Equal(told, Told(Clues(Readings.QuietAround(Ends, lasting, SyntheticReadings.Hushed).Cut(Ends, 0.9).Seen(Starts)), ThemeClue.TailLength), 6);
    }

    [Theory(DisplayName = "BR-CD-025: adverts that end within 1.5 seconds of the start are told by 1")]
    [InlineData(58.48, 0)]
    [InlineData(58.5, 1)]
    [InlineData(60, 1)]
    public void AdvertsBeforeTheStartAreTold(double advertsEnd, double told)
        => Assert.Equal(told, Told(Clues(Song.Silent(advertsEnd - 30, advertsEnd)), ThemeClue.AfterAdvert));

    [Theory(DisplayName = "BR-CD-025: adverts that start within 1.5 seconds of the end are told by 1")]
    [InlineData(160, 1)]
    [InlineData(161.5, 1)]
    [InlineData(161.52, 0)]
    public void AdvertsAfterTheEndAreTold(double advertsStart, double told)
        => Assert.Equal(told, Told(Clues(Song.Silent(advertsStart, advertsStart + 30)), ThemeClue.BeforeAdvert));

    [Theory(DisplayName = "BR-CD-025: adverts that end in the silence it starts in are told by 1, however far from its start their end lies in it")]
    [InlineData(57.6, 60)]
    [InlineData(56, 60)]
    [InlineData(60, 64)]
    public void AdvertsThatShareTheSilenceAtTheStartAreTold(double from, double to)
        => Assert.Equal(1, Told(OnlyClues(Song.Quiet(from, to).Silent(((from + to) / 2) - 30, ((from + to) / 2) - 15)), ThemeClue.AfterAdvert));

    [Theory(DisplayName = "BR-CD-025: adverts that start in the silence it ends in are told by 1, however far from its end their start lies in it")]
    [InlineData(160, 162.4)]
    [InlineData(160, 164)]
    [InlineData(156, 160)]
    public void AdvertsThatShareTheSilenceAtTheEndAreTold(double from, double to)
        => Assert.Equal(1, Told(OnlyClues(Song.Quiet(from, to).Silent(((from + to) / 2) + 15, ((from + to) / 2) + 30)), ThemeClue.BeforeAdvert));

    [Fact(DisplayName = "BR-CD-025: how unevenly the sound goes on is the deviation of the steps from one second's loudness to the next")]
    public void UnevennessIsTheDeviationOfTheSteps()
    {
        SyntheticReadings readings = Song;

        for (double at = 60.2; at < 159; at += 2)
        {
            readings.Quiet(at, at + 1, 60);
        }

        Assert.Equal(10, Told(Clues(readings), ThemeClue.Unevenness), 1);
    }

    [Fact(DisplayName = "BR-CD-025: a second is as loud as its power is on average, so one that is soft for half of it is 3 dB softer")]
    public void ASecondIsAsLoudAsItsPower()
    {
        SyntheticReadings readings = Song;

        for (double at = 60.2; at < 159; at += 2)
        {
            readings.Quiet(at, at + 0.5, SyntheticReadings.BetweenWords);
        }

        Assert.Equal(2.967, Told(Clues(readings), ThemeClue.Unevenness));
    }

    [Fact(DisplayName = "BR-CD-025: sound that grows by the same step every second is even")]
    public void SoundThatGrowsSteadilyIsEven()
    {
        SyntheticReadings readings = Song;

        for (int second = 0; second < 100; second++)
        {
            readings.Quiet(60.2 + second, Math.Min(61.2 + second, 159.8), (byte)(130 - second));
        }

        Assert.Equal(0, Told(Clues(readings), ThemeClue.Unevenness));
    }

    [Fact(DisplayName = "BR-CD-025: what is left over after the last whole second is not measured for unevenness")]
    public void WhatIsLeftAfterTheLastSecondIsNotMeasured()
        => Assert.Equal(0, Told(Clues(Song.Quiet(159.2, 159.8, SyntheticReadings.BetweenWords)), ThemeClue.Unevenness));

    [Theory(DisplayName = "BR-CD-025: a digital silence of 0.4 seconds or longer at the start is told by 1")]
    [InlineData(0.36, 0)]
    [InlineData(0.4, 1)]
    public void ADigitalSilenceAtTheStartIsTold(double lasting, double told)
        => Assert.Equal(told, Told(Clues(Readings.QuietAround(Starts, 0.6, SyntheticReadings.Hushed).QuietAround(Starts, lasting).Seen(Ends)), ThemeClue.HeadSilence));

    [Theory(DisplayName = "BR-CD-025: a digital silence elsewhere tells nothing about the start")]
    [InlineData(33)]
    [InlineData(300.7)]
    public void ADigitalSilenceElsewhereIsNotTold(double at)
        => Assert.Equal(0, Told(Clues(Song.Silent(at)), ThemeClue.HeadSilence));

    [Fact(DisplayName = "BR-CD-025: the programme's own sound is measured between the guide's start and end")]
    public void TheProgrammesOwnSoundIsMeasuredWithinTheProgramme()
    {
        SyntheticReadings outside = Readings.Quiet(0, 1000, 60).Channels(0, 1000, 150).Seen(1100, 1200);

        IReadOnlyList<double> within = Clues(outside, Context(starts: 1000, ends: 1790));
        IReadOnlyList<double> mostlyOutside = Clues(outside, Context(starts: 0, ends: 1201));

        Assert.Equal((0, 0), (Told(within, ThemeClue.Level), Told(within, ThemeClue.Likeness)));
        Assert.Equal((10, 0.4), (Told(mostlyOutside, ThemeClue.Level), Told(mostlyOutside, ThemeClue.Likeness)));
    }

    [Fact(DisplayName = "BR-CD-025: what plays in adverts is no part of the programme's own sound")]
    public void AdvertsAreNoPartOfTheProgrammesOwnSound()
    {
        IReadOnlyList<double> besideSoftAdverts = Clues(Song.Quiet(200, 260, SyntheticReadings.BetweenWords).Silent(200, 215, 230, 245, 260));
        IReadOnlyList<double> besideLoudAdverts = Clues(Song.Silent(200, 215, 230, 245, 260));

        Assert.Equal(Told(besideLoudAdverts, ThemeClue.SoftShare), Told(besideSoftAdverts, ThemeClue.SoftShare));
    }

    [Theory(DisplayName = "BR-CD-025: a programme with less than 60 seconds outside adverts is measured over the whole recording")]
    [InlineData(59, 10)]
    [InlineData(60, 0)]
    [InlineData(61, 0)]
    public void AShortProgrammeIsMeasuredOverTheWholeRecording(double lasts, double told)
        => Assert.Equal(told, Told(ThemeCandidatesTests.Candidates(Readings.Quiet(200, 1800, 60).Seen(60, 116), Context(starts: 70, ends: 70 + lasts)).Single().Clues, ThemeClue.Level));

    [Theory(DisplayName = "BR-CD-025: sound that was lost in a stretch is not measured there")]
    [InlineData(100, 125)]
    [InlineData(100.01, 124.99)]
    [InlineData(60.3, 159.7)]
    public void LostSoundIsNotMeasured(double from, double to)
    {
        IReadOnlyList<double> clues = Clues(Song.Lost(from, to));

        Assert.Equal((0, 0, 0), (Told(clues, ThemeClue.SoftShare), Told(clues, ThemeClue.Level), Told(clues, ThemeClue.Unevenness)));
    }

    [Fact(DisplayName = "BR-CD-025: a step of 20 milliseconds of which a part was lost is not measured")]
    public void AStepPartlyLostIsNotMeasured()
    {
        SyntheticReadings Hushed() => Song.Quiet(100, 125, 71);

        IReadOnlyList<double> partly = Clues(Hushed().Unseen(100.01, 124.99));
        IReadOnlyList<double> wholly = Clues(Hushed().Unseen(100, 125));

        Assert.Equal(wholly, partly);
        Assert.NotEqual(wholly, Clues(Hushed().Unseen(100.02, 125)));
        Assert.NotEqual(wholly, Clues(Hushed().Unseen(100, 124.98)));
    }

    [Fact(DisplayName = "BR-CD-025: a second of which a part was lost has no strength to compare with the seconds beside it")]
    public void ASecondPartlyLostHasNoStrength()
    {
        Assert.Equal(0, Told(Clues(Song.Quiet(99.7, 100, 60).Lost(100, 105)), ThemeClue.Unevenness));
        Assert.NotEqual(0, Told(Clues(Song.Quiet(99.7, 100, 60)), ThemeClue.Unevenness));
    }

    [Fact(DisplayName = "BR-CD-025: a stretch no whole step of which is known tells nothing")]
    public void AStretchLostAsAWholeTellsNothing()
    {
        IReadOnlyList<double> known = Clues(Song.Quiet(60.2, 159.8, 71).Captioned(second => second is >= 60 and < 85));
        IReadOnlyList<double> unknown = Clues(Song.Quiet(60.2, 159.8, 71).Captioned(second => second is >= 60 and < 85).Unseen(60.2, 159.8));

        Assert.All([ThemeClue.SoftShare, ThemeClue.Level, ThemeClue.CaptionShare], clue => Assert.NotEqual(0, Told(known, clue)));
        Assert.All([ThemeClue.SoftShare, ThemeClue.Level, ThemeClue.CaptionShare, ThemeClue.Unevenness], clue => Assert.Equal(0, Told(unknown, clue)));
    }

    [Fact(DisplayName = "BR-CD-025: the sound before a loss and the sound after it are no neighbours, so what lies between them is no step")]
    public void TheSoundsBesideALossAreNoNeighbours()
    {
        SyntheticReadings readings = Song.Quiet(105, 159.8, 60).Lost(100, 105);

        Assert.Equal(0, Told(Clues(readings), ThemeClue.Unevenness));
        Assert.NotEqual(0, Told(Clues(Song.Quiet(100, 159.8, 60)), ThemeClue.Unevenness));
    }

    [Theory(DisplayName = "BR-CD-025: a second any of which was lost is not looked at for captions")]
    [InlineData(100, 110, 25 / 90d)]
    [InlineData(100.5, 110.5, 25 / 89d)]
    [InlineData(60.3, 159.7, 0)]
    public void ALostSecondIsNotLookedAtForCaptions(double from, double to, double told)
        => Assert.Equal(told, Clues(Song.Captioned(second => second is >= 60 and < 85).Lost(from, to))[(int)ThemeClue.CaptionShare], 9);

    [Fact(DisplayName = "BR-CD-025: what was lost is no part of the programme's own sound, though the most of it was lost")]
    public void WhatWasLostIsNoPartOfTheProgrammesOwnSound()
    {
        IReadOnlyList<double> clues = Clues(Song.Lost(200, 1700));

        Assert.Equal((-0.003, 0), (Told(clues, ThemeClue.SoftShare), Told(clues, ThemeClue.Level)));
        Assert.Equal(0.159, Told(Clues(Song.Quiet(100, 125, 71).Lost(200, 1700)), ThemeClue.SoftShare));
    }

    [Theory(DisplayName = "BR-CD-025: a programme heard for less than 60 seconds outside adverts is measured over what was heard of the whole recording")]
    [InlineData(129, 10)]
    [InlineData(130, 0)]
    public void AProgrammeMostlyLostIsMeasuredOverWhatWasHeard(double lostFrom, double told)
    {
        SyntheticReadings readings = Readings.Quiet(0, 60, 60).Quiet(116, 130, 60).Seen(60, 116).Lost(lostFrom, 1800);

        Assert.Equal(told, Told(ThemeCandidatesTests.Candidates(readings, Context(starts: 70)).Single().Clues, ThemeClue.Level));
    }

    private static IReadOnlyList<double> OnlyClues(SyntheticReadings readings) => Assert.Single(ThemeCandidatesTests.Candidates(readings, Context())).Clues;

    private static IReadOnlyList<double> Clues(SyntheticReadings readings, SegmentContext? context = null)
        => ThemeCandidatesTests.Candidates(readings, context ?? Context()).Single(candidate => Math.Abs(candidate.Place.Ends.TotalSeconds - candidate.Place.Starts.TotalSeconds - 100) < 1).Clues;

    private static double Told(IReadOnlyList<double> clues, ThemeClue clue) => Math.Round(clues[(int)clue], 3);
}

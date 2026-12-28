using Carina.Domain.Programmes;
using Carina.Domain.Segments;
using Carina.TestSupport;

using static Carina.Domain.Tests.Unit.Segments.SyntheticCorners;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentDetectorTests
{
    private const double Length = 1800;

    [Fact(DisplayName = "a recording that looks like a public broadcaster's, its logo on almost throughout and two of its cuts a minute apart by chance, is nothing found with no share taken by breaks")]
    public void APublicBroadcastersRecordingHasNoBreaks()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 137, 263.5, 371, 512.5, 600, 660, 777, 1033.5, 1290, 1601, 1700)
            .Corners(Drawn((int)Length, TopRight, second => second < 1500, 5))
            .Evidence();

        SegmentDetection detection = ByTheRules(evidence, Context());

        Assert.Equal(SegmentDetectionState.NothingFound, detection.State);
        Assert.Equal(0, detection.CmShare);
        Assert.DoesNotContain(detection.Segments, segment => segment.Kind is SegmentKind.Break);
    }

    [Fact(DisplayName = "a recording that looks like home shopping, a cut every minute from its start to its end, is breaks by its shape between its first cut and its last and discarded, keeping its sequence and the share")]
    public void HomeShoppingIsDiscarded()
    {
        SegmentDetection detection = ByTheRules(
            Cuts(new SyntheticReadings(Length), [.. Enumerable.Range(1, 29).Select(minute => minute * 60.0)]).Evidence(),
            Context());

        Assert.Equal(SegmentDetectionState.Discarded, detection.State);
        Assert.Equal(1680.0 / 1800, detection.CmShare, 9);
        Assert.Contains(detection.Segments, segment => segment.Kind is SegmentKind.Break);
    }

    [Fact(DisplayName = "BR-CD-014: a pod of four adverts as broadcast, each a little off 15 seconds between the silences edits leave and the picture changing less than the rules' level at them, is one break, a pause inside an advert being no cut between adverts")]
    public void APodAsBroadcastIsOneBreak()
    {
        SyntheticReadings readings = new(Length);

        foreach (double join in new[] { 600, 614.7, 629.8, 644.6, 659.8 })
        {
            readings.QuietAround(join).Cut(join, 0.2);
        }

        Assert.Equal([(600d, 659.8)], Breaks(ByTheRules(readings.QuietAround(637, 0.3, SyntheticReadings.Pause).Evidence(), Context())));
    }

    [Fact(DisplayName = "BR-CD-014: an advert with a digital silence shorter than 0.4 seconds inside it, at a change of scene, is still one advert, so the pod around it is one break from cut to cut")]
    public void AShortDigitalSilenceInsideAnAdvertCutsNothing()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 600, 615, 645, 660).Quiet(639.9, 640.12).Cut(640, 0.9).Evidence();

        Assert.Equal([(600d, 660d)], Breaks(ByTheRules(evidence, Context())));
    }

    [Fact(DisplayName = "BR-CD-014: a pod whose adverts lie between digital silences of unequal length, a multiple of 15 seconds from the end of one silence to the end of the next and not between their middles, is one break from the middle of its first silence to the middle of its last")]
    public void APodBetweenLongSilencesIsOneBreakFromMiddleToMiddle()
    {
        SegmentEvidence evidence = new SyntheticReadings(Length)
            .Quiet(600, 600.6).Cut(600.3, 0.9)
            .Quiet(627.6, 630.6).Cut(629.1, 0.9)
            .Quiet(644.8, 645.6).Cut(645.2, 0.9)
            .Evidence();

        Assert.Equal([(600.3, 645.2)], Breaks(ByTheRules(evidence, Context())));
    }

    [Fact(DisplayName = "BR-CD-014: the programme after a pod, running to a cut 31.9 seconds on, is no advert though a longer pause at a change of scene lies within two seconds of the pod's last cut, that cut keeping the middle of its own digital silence")]
    public void ThePodsLastCutKeepsItsOwnMiddle()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 600, 615, 630, 661.9).Quiet(630.9, 632.1, SyntheticReadings.Pause).Cut(631.5, 0.9).Evidence();

        Assert.Equal([(600d, 630d)], Breaks(ByTheRules(evidence, Context())));
    }

    [Fact(DisplayName = "BR-CD-014: in a pod of four adverts between the seams a broadcast leaves, an advert parted in three by a black frame and a pause is still one, so the pod is found whole at 1")]
    public void AnAdvertCutInsideAPodLeavesNoHole()
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length).Spoken(0, 600).Spoken(660, Length), 600, 615, 630, 645, 660)
            .Black(634, 634.3)
            .Quiet(640, 640.3, SyntheticReadings.Pause)
            .Evidence();

        Assert.Equal(
            [(0d, 600d, SegmentKind.Programme, null), (600d, 660d, SegmentKind.Break, 1d), (660d, Length, SegmentKind.Programme, null)],
            Shown(evidence, Context()));
    }

    [Fact(DisplayName = "BR-CD-021: the logo going and coming back cuts nothing, so an opening of 90 seconds in a first episode that hides it here and there is found whole")]
    public void AnOpeningTheLogoComesAndGoesInIsFoundWhole()
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length).Spoken(0, 60).Spoken(150, Length), 60, 150)
            .Corners(Drawn((int)Length, TopRight, second => second is not ((>= 60 and < 75) or (>= 120 and < 150) or >= 1500), 4))
            .Evidence();

        Assert.Equal([0d, 60, 150, Length], RuledRecording.Of(evidence, Context()).Candidates.Select(candidate => candidate.At.TotalSeconds));
        Assert.Equal(
            [(0d, 60d, SegmentKind.Programme, null), (60d, 150d, SegmentKind.Opening, 1d), (150d, Length, SegmentKind.Programme, null)],
            Shown(evidence, Context()));
    }

    [Fact(DisplayName = "BR-CD-014, BR-CD-021: a shallow pause at a change of scene, inside an advert of a pod and inside an opening, is a candidate but no cut between adverts, so the pod is one break and the opening one opening")]
    public void AShallowPauseAtAChangeOfSceneCutsNothing()
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length).Spoken(0, 60).Spoken(150, 600).Spoken(645, Length), 60, 150, 600, 615, 630, 645)
            .QuietAround(105, 0.4, SyntheticReadings.Pause)
            .Cut(105, 0.9)
            .QuietAround(622, 0.4, SyntheticReadings.Pause)
            .Cut(622, 0.9)
            .Evidence();

        Assert.Equal(
            [105d, 622],
            RuledRecording.Of(evidence, Context()).Candidates
                .Where(candidate => candidate.Cues.HasFlag(BoundaryCue.SilentCut) && candidate.Cut is null)
                .Select(candidate => candidate.At.TotalSeconds));
        Assert.Equal(
            [
                (0d, 60d, SegmentKind.Programme, null), (60d, 150d, SegmentKind.Opening, 1d), (150d, 600d, SegmentKind.Programme, null),
                (600d, 645d, SegmentKind.Break, 1d), (645d, Length, SegmentKind.Programme, null),
            ],
            Shown(evidence, Context()));
    }

    [Theory(DisplayName = "BR-CD-023: the levels a silence, a black frame and a change of scene are read at are those of the rules, so a pause at -52 dBFS just before the adverts that follow an opening moves neither")]
    [InlineData(100, 0.9)]
    [InlineData(104, 0.9)]
    [InlineData(140, 0.29)]
    public void WhatIsReadIsReadAtTheLevelsOfTheRules(byte level, double changed)
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length), 60, 150).Quiet(148.2, 148.6, level).Cut(148.4, changed).Evidence();
        SegmentContext context = Context([new CatalogHeard(TimeSpan.FromSeconds(150), TimeSpan.FromSeconds(165), SegmentKind.Break, 0.9)]);

        Assert.Equal(
            [
                (0d, 60d, SegmentKind.Programme, null), (60d, 150d, SegmentKind.Opening, 1d), (150d, 165d, SegmentKind.Break, 1d),
                (165d, Length, SegmentKind.Programme, null),
            ],
            Shown(evidence, context));
    }

    [Fact(DisplayName = "BR-CD-021, BR-CD-023: a first episode shows its opening and its ending of 90 seconds and its adverts at a probability of 1, and they count for nothing in the share the breaks take")]
    public void AFirstEpisodeShowsItsOpeningAndItsEnding()
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length), 60, 150, 165, 180, 1640, 1730).Evidence();

        SegmentDetection detection = ByTheRules(evidence, Context());

        Assert.Equal(
            [
                (0d, 60d, SegmentKind.Programme, null), (60d, 150d, SegmentKind.Opening, 1d), (150d, 180d, SegmentKind.Break, 1d),
                (180d, 1640d, SegmentKind.Programme, null), (1640d, 1730d, SegmentKind.Ending, 1d), (1730d, Length, SegmentKind.Programme, null),
            ],
            Shown(evidence, Context()));
        Assert.Equal((SegmentDetectionState.Marked, 30 / Length), (detection.State, detection.CmShare));
    }

    [Theory(DisplayName = "BR-CD-021, BR-CD-023: the sponsors' screen at the end of an opening stays the programme")]
    [InlineData(144.8)]
    [InlineData(139.8)]
    public void TheSponsorsScreenStaysTheProgramme(double sponsors)
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length), 60, sponsors, 150, 165, 180).Evidence();

        Assert.Equal(
            [
                (0d, 60d, SegmentKind.Programme, null), (60d, sponsors, SegmentKind.Opening, 1d), (sponsors, 150d, SegmentKind.Programme, null),
                (150d, 180d, SegmentKind.Break, 1d), (180d, Length, SegmentKind.Programme, null),
            ],
            Shown(evidence, Context()));
        Assert.Equal(30 / Length, ByTheRules(evidence, Context()).CmShare, 9);
    }

    [Theory(DisplayName = "BR-CD-022, BR-CD-023: a later episode of an anime or a drama shows the opening by its song and its pictures, which another episode has too")]
    [InlineData(7)]
    [InlineData(3)]
    public void ALaterEpisodeShowsItsSong(int genre)
    {
        SyntheticReadings readings = Seams(new SyntheticReadings(Length), 60, 130);
        CatalogHeard song = new(TimeSpan.FromSeconds(60.5), TimeSpan.FromSeconds(129.5), SegmentKind.Opening, 0.8);
        SegmentContext alone = new(null, null, [new ProgrammeGenre(genre, 0)], [song]);
        SegmentContext beside = new(null, null, [new ProgrammeGenre(genre, 0)], [song]) { Others = [ThemeScenes.AnotherEpisode((60, 130))] };

        Assert.Equal(
            [(0d, 60d, SegmentKind.Programme), (60d, 130d, SegmentKind.Opening), (130d, Length, SegmentKind.Programme)],
            ByTheRules(readings.Evidence(), beside).Segments.Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds, segment.Kind)));
        Assert.Equal(SegmentDetectionState.NothingFound, ByTheRules(readings.Evidence(), alone).State);
    }

    [Fact(DisplayName = "BR-CD-030: what somebody says over the opening in this episode alone stays the programme, and the opening is shown beside the voice")]
    public void TheVoiceInTheOpeningStaysTheProgramme()
    {
        AssertShown([(0d, 77.5, SegmentKind.Programme), (77.5, 110d, SegmentKind.Opening), (110d, Length, SegmentKind.Programme)], 62, 77);
        AssertShown([(0d, 60d, SegmentKind.Programme), (60d, 94.5, SegmentKind.Opening), (94.5, Length, SegmentKind.Programme)], 95, 108);
        AssertShown([(0d, Length, SegmentKind.Programme)], 60, 110);

        static void AssertShown((double, double, SegmentKind)[] told, double from, double to)
        {
            SyntheticReadings readings = Seams(ThemeScenes.Readings, 60, 110).Talking(from, to, 20);
            SegmentContext beside = new(null, null, [], []) { Others = [ThemeScenes.AnotherEpisode((60, 110))] };

            Assert.Equal(told, ByTheRules(readings.Evidence(), beside).Segments.Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds, segment.Kind)));
        }
    }

    [Fact(DisplayName = "BR-CD-038, BR-CD-030: over a song told by its captions, what lies between two of its lines stays the programme, and so does what is said in this episode alone when another one plays the song")]
    public void WhatMayBeSaidOverACaptionedSongStaysTheProgramme()
    {
        SegmentEvidence evidence = ThemeScenes.Readings
            .Filmed((60, 140))
            .Talking(120, 124, 20)
            .Saying((0, CaptionLineKind.Nothing), (60, CaptionLineKind.SongMark), (80, CaptionLineKind.Nothing), (83, CaptionLineKind.SongMark), (140, CaptionLineKind.Nothing))
            .Evidence();
        OtherEpisode another = ThemeScenes.Recorded(ThemeScenes.Readings.Showing(0, ThemeScenes.Length, ThemeScenes.AnotherFilm).Sounding(105, 185, 0, 60));

        Assert.Equal([(83.5, 140d)], Openings([]));
        Assert.Equal([(83.5, 119.5)], Openings([another]));

        (double, double)[] Openings(IReadOnlyList<OtherEpisode> others)
            => [.. ByTheRules(evidence, CaptionScenes.Documentary() with { Others = others }).Segments.Where(segment => segment.Kind is SegmentKind.Opening).Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds))];
    }

    [Fact(DisplayName = "BR-CD-021, BR-CD-030: an opening told by its length of 90 seconds is shown whole, whatever sounds in it")]
    public void AnOpeningToldByItsLengthIsShownWhole()
    {
        SegmentContext beside = Context() with { Others = [ThemeScenes.AnotherEpisode((60, 150))] };

        Assert.Equal(
            [(0d, 60d, SegmentKind.Programme, null), (60d, 150d, SegmentKind.Opening, 1d), (150d, Length, SegmentKind.Programme, null)],
            Shown(Seams(ThemeScenes.Readings, 60, 150).Talking(62, 77, 20).Evidence(), beside));
    }

    [Fact(DisplayName = "BR-CD-029: with a model in use an anime shows the opening the rules did not find, at the chance the model gives it, and without one it shows none")]
    public void AModelShowsWhatTheRulesDidNotFind()
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length), 60, 130).Evidence();
        SegmentContext anime = new(null, null, [new ProgrammeGenre(7, 0)], []);
        double chance = 1 / (1 + Math.Exp(-1));

        Assert.Equal(
            [(0d, 60d, SegmentKind.Programme, null), (60d, 130d, SegmentKind.Opening, chance), (130d, Length, SegmentKind.Programme, null)],
            SegmentDetector.Detect(evidence, anime, HandMadeModels.Answering(1, SegmentKind.Opening)).Segments.Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds, segment.Kind, segment.Probability)));
        Assert.Equal(SegmentDetectionState.NothingFound, ByTheRules(evidence, anime).State);
    }

    [Fact(DisplayName = "BR-CD-023, BR-CD-029: an ending the model in use answers is shown beside the opening the rules decided, which stays at 1")]
    public void AnAnswerIsShownBesideWhatTheRulesDecided()
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length), 60, 150, 1600, 1700).Evidence();
        SegmentContext anime = new(null, null, [new ProgrammeGenre(7, 0)], []);
        double chance = 1 / (1 + Math.Exp(-2));

        Assert.Equal(
            [
                (0d, 60d, SegmentKind.Programme, null), (60d, 150d, SegmentKind.Opening, 1d), (150d, 1600d, SegmentKind.Programme, null),
                (1600d, 1700d, SegmentKind.Ending, chance), (1700d, Length, SegmentKind.Programme, null),
            ],
            SegmentDetector.Detect(evidence, anime, HandMadeModels.ForBothThemes).Segments.Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds, segment.Kind, segment.Probability)));
    }

    [Fact(DisplayName = "BR-CD-016: what lies before the cut the programme starts at is a break at 1 that counts for nothing in the share the breaks take, and the detection says where the programme starts")]
    public void WhatIsBeforeTheProgrammeIsABreakOfNoShare()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 61.7, 600, 615, 630).Evidence();

        SegmentDetection started = ByTheRules(evidence, Context(starts: TimeSpan.FromSeconds(60)));
        SegmentDetection unguided = ByTheRules(evidence, Context());

        Assert.Equal([(0d, 61.7), (600d, 630d)], Breaks(started));
        Assert.Equal((TimeSpan.FromSeconds(61.7), 1d), (started.ProgrammeFrom, started.Segments[0].Probability));
        Assert.Equal(30 / (Length - 61.7), started.CmShare, 9);
        Assert.Equal([(600d, 630d)], Breaks(unguided));
        Assert.Null(unguided.ProgrammeFrom);
    }

    [Fact(DisplayName = "BR-CD-016: a programme that starts at a pause and not at a silence is told where it starts, and what lies before it is a break")]
    public void WhatIsBeforeAPauseTheProgrammeStartsAtIsABreak()
    {
        SyntheticReadings Paused(double lasting) => Cuts(new SyntheticReadings(Length), 600, 615, 630).QuietAround(61.7, lasting, SyntheticReadings.Hushed).Cut(61.7, 0.1);

        SegmentDetection started = ByTheRules(Paused(0.4).Evidence(), Context(starts: TimeSpan.FromSeconds(60)));
        SegmentDetection flowing = ByTheRules(Paused(0.36).Evidence(), Context(starts: TimeSpan.FromSeconds(60)));

        Assert.Equal([(0d, 61.7), (600d, 630d)], Breaks(started));
        Assert.Equal(TimeSpan.FromSeconds(61.7), started.ProgrammeFrom);
        Assert.Equal([(600d, 630d)], Breaks(flowing));
        Assert.Null(flowing.ProgrammeFrom);
    }

    [Fact(DisplayName = "BR-CD-031: a break that is one long advert, longer than any the lengths alone tell, is a break from silence to silence, though it writes at the logo's place for a part of its time")]
    public void ABreakOfOneLongAdvertIsABreak()
    {
        bool Shows(int second) => second is not ((>= 300 and < 345) or (>= 900 and < 1020)) || (second is >= 980 and < 1016 && second % 3 > 0);

        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 300, 315, 330, 345, 900, 1020).Corners(Drawn((int)Length, TopRight, Shows, 5)).Evidence();

        Assert.Equal([(300d, 345d), (900d, 1020d)], Breaks(ByTheRules(evidence, Context(genres: [new ProgrammeGenre(3, 0)]))));
        Assert.Equal([(300d, 345d)], Breaks(ByTheRules(evidence, Context())));
    }

    [Fact(DisplayName = "breaks taking exactly half the recording are marked, not discarded")]
    public void ExactlyHalfIsMarked()
    {
        SegmentDetection detection = ByTheRules(Half(), Context());

        Assert.Equal(SegmentDetectionState.Marked, detection.State);
        Assert.Equal(0.5, detection.CmShare, 12);
        Assert.Equal(5, detection.Segments.Count(segment => segment.Kind is SegmentKind.Break));
        Assert.All(detection.Segments.Where(segment => segment.Kind is SegmentKind.Break), segment => Assert.Equal(TimeSpan.FromSeconds(180), segment.Length));
    }

    [Fact(DisplayName = "a recording with more than 80 stretches an hour is discarded, and one with fewer is marked")]
    public void TooManyStretchesAnHourAreDiscarded()
    {
        SegmentDetection twenty = ByTheRules(Pods(20), Context());
        SegmentDetection nineteen = ByTheRules(Pods(19), Context());

        Assert.Equal(SegmentDetectionState.Discarded, twenty.State);
        Assert.Equal(41, twenty.Segments.Count);
        Assert.Equal(300d / 1800, twenty.CmShare, 9);
        Assert.Equal(SegmentDetectionState.Marked, nineteen.State);
        Assert.Equal(39, nineteen.Segments.Count);
    }

    [Theory(DisplayName = "BR-CD-019: a stretch with no cut at its edges is a break at 1 when its sound is known for an advert in two series, and none when it is known for one in a single series, for a fixed part of the programme, or for nothing")]
    [InlineData(SegmentKind.Break, 0.9, true)]
    [InlineData(SegmentKind.Break, 0.5, false)]
    [InlineData(SegmentKind.Programme, 0.7, false)]
    [InlineData(null, null, false)]
    public void OnlyASoundKnownForAnAdvertIsABreakWithoutCuts(SegmentKind? heardAs, double? confidence, bool advert)
    {
        SegmentContext context = Context([new CatalogHeard(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(630), heardAs, confidence)]);

        SegmentDetection detection = ByTheRules(new SyntheticReadings(Length).Evidence(), context);

        Assert.Equal(advert ? [(600d, 630d, 1d)] : [], detection.Segments.Where(segment => segment.Kind is SegmentKind.Break).Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds, segment.Probability)));
        Assert.Equal(advert ? SegmentDetectionState.Marked : SegmentDetectionState.NothingFound, detection.State);
    }

    [Theory(DisplayName = "BR-CD-014, BR-CD-009: two adverts side by side between cuts are a break at 1 and offered a skip at the threshold of 0.70, in a recording whose logo cannot be learned, whatever the catalog hears them as")]
    [InlineData(null)]
    [InlineData(SegmentKind.Programme)]
    [InlineData(SegmentKind.Opening)]
    public void TheLengthsDecideABreakWhereNoLogoIsLearnedWhateverTheCatalogHears(SegmentKind? heardAs)
    {
        SegmentEvidence evidence = Seams(new SyntheticReadings(Length), 600, 615, 630).Corners(Drawn((int)Length, TopRight, _ => false, 3)).Evidence();
        CatalogHeard[] catalog = heardAs is SegmentKind kind ? [new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(630), kind, 0.9)] : [];
        SegmentDetection heard = ByTheRules(evidence, Context(catalog));
        SegmentSpan found = heard.Segments.Single(segment => segment.Kind is SegmentKind.Break);

        Assert.Equal((TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(630), 1), (found.Starts, found.Ends, found.Probability!.Value));
        Assert.True(PlaybackChapter.Of(heard.Segments, PlaybackFileClock.AsItIs, SegmentSettingsStanding.DefaultSkipThreshold).Single(chapter => chapter.Stretch.Kind is SegmentKind.Break).Skippable);
        Assert.Equal(0.70, SegmentSettingsStanding.DefaultSkipThreshold);
    }

    [Fact(DisplayName = "an advert of 15 seconds with two changes of scene inside it and nothing from the catalog is one break of 15 seconds")]
    public void ChangesOfSceneInsideAnAdvertDoNotCutIt()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 600, 615).Cut(604, 0.9).Cut(610, 0.9).Evidence();

        SegmentDetection detection = ByTheRules(evidence, Context());
        SegmentSpan advert = detection.Segments.Single(segment => segment.Kind is SegmentKind.Break);

        Assert.Equal(SegmentDetectionState.Marked, detection.State);
        Assert.Equal((TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615)), (advert.Starts, advert.Ends));
    }

    [Fact(DisplayName = "programme with captions coming and going is one stretch of programme, cut nowhere by the captions")]
    public void CaptionsComingAndGoingDoNotCutTheProgramme()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 600, 615).Captioned(second => second < 600 && second % 9 < 5).Evidence();

        SegmentDetection detection = ByTheRules(evidence, Context());

        Assert.Equal([TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(615)], detection.Snaps);
        Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(600), SegmentKind.Programme), (detection.Segments[0].Starts, detection.Segments[0].Ends, detection.Segments[0].Kind));
    }

    [Fact(DisplayName = "BR-CD-012: what is drawn in the corner through more than a minute of adverts too is not learned for the logo, so they stay a break, as they do when the logo is gone from them")]
    public void WhatIsDrawnThroughAnAdvertTooIsNotTheLogo()
    {
        SyntheticReadings branded = Cuts(new SyntheticReadings(Length), 600, 660, 720).Corners(Drawn((int)Length, TopRight, second => second is not (>= 1000 and < 1300), 6));
        SyntheticReadings dark = Cuts(new SyntheticReadings(Length), 600, 660, 720).Corners(Drawn((int)Length, TopRight, second => second is not (>= 600 and < 900), 6));

        Assert.Equal([(600d, 720d)], Breaks(ByTheRules(branded.Evidence(), Context())));
        Assert.Equal([(600d, 720d)], Breaks(ByTheRules(dark.Evidence(), Context())));
    }

    [Fact(DisplayName = "BR-CD-016: a recording that stops just after its programme's start by the guide, silent at its end, is detected as the programme")]
    public void ARecordingThatStopsAtTheProgrammesStartIsDetected()
    {
        SegmentDetection detection = ByTheRules(new SyntheticReadings(62).QuietAround(61.5, 0.8).Evidence(), Context(starts: TimeSpan.FromSeconds(60)));

        Assert.Equal(SegmentDetectionState.NothingFound, detection.State);
        Assert.Null(detection.ProgrammeFrom);
    }

    [Fact(DisplayName = "BR-CD-014: two silences half a minute apart are an advert's edges when they were broadcast, and none when they stand for sound that never came")]
    public void LostSoundEdgesNoAdvert()
    {
        Assert.Equal([(600d, 630d)], Breaks(ByTheRules(new SyntheticReadings(Length).QuietAround(600).QuietAround(630).Evidence(), Context())));
        Assert.Empty(Breaks(ByTheRules(new SyntheticReadings(Length).Lost(599.74, 600.26).Lost(629.74, 630.26).Evidence(), Context())));
    }

    [Fact(DisplayName = "the same readings and context give the same detection every time, whatever order the catalog is handed over in")]
    public void TheSameInputGivesTheSameDetection()
    {
        SegmentEvidence evidence = Cuts(new SyntheticReadings(Length), 300, 360, 600, 630, 900, 1020).Cut(607, 0.9).Cut(615, 0.9)
            .Corners(Drawn((int)Length, TopRight, second => second is not ((>= 300 and < 360) or (>= 900 and < 1020)), 7))
            .Captioned(second => second % 10 < 6)
            .Channels(900, 1020, 100)
            .Evidence();
        CatalogHeard[] catalog =
        [
            new(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(630), SegmentKind.Break),
            new(TimeSpan.FromSeconds(1500), TimeSpan.FromSeconds(1510), SegmentKind.Programme),
        ];

        SegmentDetection once = SegmentDetector.Detect(evidence, Context(catalog), HandMadeModels.ForBothThemes);
        SegmentDetection again = SegmentDetector.Detect(evidence, Context([.. catalog.Reverse()]), HandMadeModels.ForBothThemes);

        Assert.Equal(Summary(once), Summary(again));
        Assert.Equal(once.Snaps, again.Snaps);
        Assert.Equal(SegmentDetectionState.Marked, once.State);
    }

    [Fact(DisplayName = "nothing is detected without readings and a context")]
    public void NothingIsDetectedWithoutWhatItReads()
    {
        SegmentEvidence evidence = new SyntheticReadings(Length).Evidence();

        Assert.Throws<ArgumentNullException>(() => ByTheRules(null!, Context()));
        Assert.Throws<ArgumentNullException>(() => ByTheRules(evidence, null!));
    }

    private static SegmentDetection ByTheRules(SegmentEvidence evidence, SegmentContext context) => SegmentDetector.Detect(evidence, context, null);

    private static (double Starts, double Ends, SegmentKind Kind, double? Probability)[] Shown(SegmentEvidence evidence, SegmentContext context)
        => [.. ByTheRules(evidence, context).Segments.Select(segment => (segment.Starts.TotalSeconds, segment.Ends.TotalSeconds, segment.Kind, segment.Probability))];

    private static (double Starts, double Ends)[] Breaks(SegmentDetection detection)
        => [.. detection.Segments.Where(segment => segment.Kind is SegmentKind.Break).Select(segment => (Math.Round(segment.Starts.TotalSeconds, 2), Math.Round(segment.Ends.TotalSeconds, 2)))];

    private static SegmentEvidence Half()
        => Cuts(new SyntheticReadings(Length), [.. new[] { 80.0, 447, 814, 1181, 1548 }.SelectMany(pod => new[] { pod, pod + 60, pod + 120, pod + 180 })]).Evidence();

    private static SegmentEvidence Pods(int many)
        => Cuts(new SyntheticReadings(Length), [.. Enumerable.Range(0, many).SelectMany(pod => new[] { 70 + (85.0 * pod), 85 + (85.0 * pod) })]).Evidence();

    private static SyntheticReadings Seams(SyntheticReadings readings, params double[] at)
    {
        foreach (double second in at)
        {
            readings.QuietAround(second, 1).Cut(second, 0.9);
        }

        return readings;
    }

    private static SyntheticReadings Cuts(SyntheticReadings readings, params double[] at)
    {
        foreach (double second in at)
        {
            readings.QuietAround(second).Cut(second, 0.9);
        }

        return readings;
    }

    private static string Summary(SegmentDetection detection)
        => $"{detection.State} {detection.CmShare:F12} {string.Join(" ", detection.Segments.Select(segment => $"{segment.Starts}-{segment.Ends}:{segment.Kind}:{segment.Probability:F9}"))}";

    private static SegmentContext Context(IReadOnlyList<CatalogHeard>? catalog = null, TimeSpan? starts = null, IReadOnlyList<ProgrammeGenre>? genres = null)
        => new(starts, null, genres ?? [], catalog ?? []);

    private static readonly TimeSpan HalfAnHour = TimeSpan.FromMinutes(30);

    private static readonly SegmentContext Bare = new(null, null, [], []);

    private static readonly Marks NothingFound = new(SegmentDetectionState.NothingFound, 0, []);

    private static readonly Marks APodAtFiveMinutes = Marked(60 / Length, Programme(0, 300), Break(300, 360), Programme(360, 1800));

    private static readonly Dictionary<string, Scenario> Listed = new(StringComparer.Ordinal)
    {
        ["nothing observed"] = new(new Observation(), HalfAnHour, NothingFound),
        ["one cut on its own"] = new(Observed(At(600)), HalfAnHour, NothingFound),
        ["shallow pauses every minute"] = new(new Observation { Pauses = [.. Enumerable.Range(1, 20).Select(step => Quiet(At(60 * step)))] }, HalfAnHour, NothingFound),
        ["shallow pauses a grid apart at changes of scene"] = new(
            new Observation { Pauses = [Quiet(At(300)), Quiet(At(330)), Quiet(At(360))], Scenes = [new Scene(At(300), 0.9), new Scene(At(330), 0.9), new Scene(At(360), 0.9)] },
            HalfAnHour,
            NothingFound),
        ["shallow pauses a grid apart under black"] = new(
            new Observation
            {
                Pauses = [Quiet(At(300)), Quiet(At(330)), Quiet(At(360))],
                Blacks = [new Stretch(At(299.8), At(300.2)), new Stretch(At(329.8), At(330.2)), new Stretch(At(359.8), At(360.2))],
            },
            HalfAnHour,
            NothingFound),
        ["a pod of adverts"] = new(Observed(At(300), At(330), At(360)), HalfAnHour, APodAtFiveMinutes),
        ["an advert alone on the grid"] = new(Observed(At(300), At(360)), HalfAnHour, APodAtFiveMinutes),
        ["an advert alone off the grid between short silences"] = new(Observed(At(300), At(360.5)), HalfAnHour, NothingFound),
        ["an advert alone off the grid between silences of a second"] = new(
            new Observation { Silences = [Quiet(At(300), 1), Quiet(At(360.5), 1)] },
            HalfAnHour,
            Marked(60.5 / Length, Programme(0, 300), Break(300, 360.5), Programme(360.5, 1800))),
        ["two pods cut at every advert"] = new(
            Observed([At(300), At(330), At(360), .. Enumerable.Range(0, 9).Select(advert => At(900 + (15 * advert)))]),
            HalfAnHour,
            Marked(180 / Length, Programme(0, 300), Break(300, 360), Programme(360, 900), Break(900, 1020), Programme(1020, 1800))),
        ["a pod not cut at its adverts"] = new(Observed(At(900), At(1020)), HalfAnHour, NothingFound),
        ["a stretch of 75 seconds between cuts"] = new(Observed(At(900), At(975)), HalfAnHour, NothingFound),
        ["a pair 20 seconds apart"] = new(Observed(At(300), At(320)), HalfAnHour, NothingFound),
        ["a pair off the grid beyond the tolerance"] = new(Observed(At(300), At(362.5)), HalfAnHour, NothingFound),
        ["a pair further apart than a pod ever is"] = new(Observed(At(300), At(600)), TimeSpan.FromHours(1), NothingFound),
        ["a pod off the grid that ends on its cut"] = new(
            Observed(At(300), At(330), At(360.4)),
            HalfAnHour,
            Marked(60.4 / Length, Programme(0, 300), Break(300, 360.4), Programme(360.4, 1800))),
        ["an advert just inside the tolerance beside another"] = new(
            Observed(At(300), At(330), At(360.5)),
            HalfAnHour,
            Marked(60.5 / Length, Programme(0, 300), Break(300, 360.5), Programme(360.5, 1800))),
        ["an advert just outside the tolerance beside another"] = new(
            Observed(At(300), At(330), At(360.6)),
            HalfAnHour,
            Marked(30 / Length, Programme(0, 300), Break(300, 330), Programme(330, 1800))),
        ["an advert two seconds off the grid beside another"] = new(
            Observed(At(300), At(330), At(362)),
            HalfAnHour,
            Marked(30 / Length, Programme(0, 300), Break(300, 330), Programme(330, 1800))),
        ["two pods that overlap"] = new(
            Observed(At(300), At(330), At(360), At(420)),
            HalfAnHour,
            Marked(120 / Length, Programme(0, 300), Break(300, 420), Programme(420, 1800))),
        ["a sliver of programme between two pods"] = new(
            Observed(At(300), At(360), At(361.5), At(421.5)),
            HalfAnHour,
            Marked(121.5 / Length, Programme(0, 300), Break(300, 421.5), Programme(421.5, 1800))),
        ["a pod starting almost at the beginning"] = new(
            Observed(At(1.5), At(31.5), At(61.5)),
            HalfAnHour,
            Marked(61.5 / Length, Break(0, 61.5), Programme(61.5, 1800))),
        ["an advert cut by the start before a pod"] = new(
            Observed(At(7), At(22), At(37)),
            HalfAnHour,
            Marked(37 / Length, Break(0, 37), Programme(37, 1800))),
        ["an advert cut by the end after a pod"] = new(
            Observed(At(1763), At(1778), At(1793)),
            HalfAnHour,
            Marked(37 / Length, Programme(0, 1763), Break(1763, 1800))),
        ["an advert cut by the start before an advert alone"] = new(
            Observed(At(7), At(37)),
            HalfAnHour,
            Marked(37 / Length, Break(0, 37), Programme(37, 1800))),
        ["breaks taking more than half the length"] = new(
            ObservedPods(9, every: 190, adverts: 7),
            HalfAnHour,
            new Marks(SegmentDetectionState.Discarded, 945 / Length, [])),
        ["what was observed past the end"] = new(
            Observed(At(1740), At(1800), At(1860)),
            HalfAnHour,
            Marked(60 / Length, Programme(0, 1740), Break(1740, 1800))),
    };

    public static TheoryData<string> Scenarios => [.. Listed.Keys];

    [Theory(DisplayName = "BR-CD-014, BR-CD-018: the rules find the breaks each scenario marks")]
    [MemberData(nameof(Scenarios))]
    public void TheRulesFindWhatEachScenarioMarks(string scenario)
    {
        SegmentDetection detected = Detected(scenario);
        Marks marked = Listed[scenario].Marks;

        Assert.Equal(marked.State, detected.State);
        Assert.Equal(marked.Share, detected.CmShare, 9);
        Assert.Equal(
            marked.Segments,
            detected.State is SegmentDetectionState.Marked ? detected.Segments.Select(segment => (segment.Starts, segment.Ends, segment.Kind)) : []);
    }

    [Fact(DisplayName = "BR-CD-014, BR-CD-018: a pod off the grid, one near an end of the recording and pods over half its length are broken at their own cuts")]
    public void TheBreaksAreBrokenAtTheirOwnCuts()
    {
        SegmentDetection offTheGrid = Detected("a pod off the grid that ends on its cut");
        SegmentDetection sliver = Detected("a sliver of programme between two pods");
        SegmentDetection early = Detected("a pod starting almost at the beginning");
        SegmentDetection late = Detected("what was observed past the end");
        SegmentDetection over = Detected("breaks taking more than half the length");

        Assert.Equal((At(300), At(360.4)), Break(offTheGrid));
        Assert.Equal((At(300), At(421.5)), Break(sliver));
        Assert.Equal((TimeSpan.Zero, At(61.5)), Break(early));
        Assert.Equal(2, early.Segments.Count);
        Assert.Equal((At(1740), HalfAnHour), Break(late));
        Assert.Equal(SegmentDetectionState.Discarded, over.State);
        Assert.Equal(945d / 1800d, over.CmShare, 9);
        Assert.Equal(9, over.Segments.Count(segment => segment.Kind is SegmentKind.Break));
    }

    private static SegmentDetection Detected(string scenario)
    {
        (Observation observed, TimeSpan length, Marks _) = Listed[scenario];

        return ByTheRules(Translated(observed, length), Bare);
    }

    private static (TimeSpan Starts, TimeSpan Ends) Break(SegmentDetection detection)
    {
        SegmentSpan found = detection.Segments.Single(segment => segment.Kind is SegmentKind.Break);

        return (found.Starts, found.Ends);
    }

    private static SegmentEvidence Translated(Observation evidence, TimeSpan length)
    {
        double reach = new[] { length }
            .Concat(evidence.Silences.Select(quiet => quiet.Ends))
            .Concat(evidence.Pauses.Select(quiet => quiet.Ends))
            .Concat(evidence.Blacks.Select(black => black.Ends))
            .Concat(evidence.Scenes.Select(scene => scene.At))
            .Max()
            .TotalSeconds + 1;
        SyntheticReadings readings = new(length.TotalSeconds, reach);

        foreach (Stretch quiet in evidence.Silences)
        {
            readings.QuietAround((quiet.Starts + ((quiet.Ends - quiet.Starts) / 2)).TotalSeconds, (quiet.Ends - quiet.Starts).TotalSeconds);
        }

        foreach (Stretch quiet in evidence.Pauses)
        {
            readings.QuietAround((quiet.Starts + ((quiet.Ends - quiet.Starts) / 2)).TotalSeconds, (quiet.Ends - quiet.Starts).TotalSeconds, SyntheticReadings.Pause);
        }

        foreach (Scene scene in evidence.Scenes)
        {
            readings.Cut(scene.At.TotalSeconds, scene.Score);
        }

        foreach (Stretch black in evidence.Blacks)
        {
            readings.Black(black.Starts.TotalSeconds, black.Ends.TotalSeconds);
        }

        return readings.Evidence();
    }

    private static TimeSpan At(double second) => TimeSpan.FromSeconds(second);

    private static Stretch Quiet(TimeSpan around, double lasting = 0.5) => new(around - TimeSpan.FromSeconds(lasting / 2), around + TimeSpan.FromSeconds(lasting / 2));

    private static Observation Observed(params TimeSpan[] boundaries)
        => new()
        {
            Silences = [.. boundaries.Select(at => Quiet(at))],
            Scenes = [.. boundaries.Select(at => new Scene(at, 0.9))],
        };

    private static Observation ObservedPods(int many, double every, int adverts)
        => Observed([.. Enumerable.Range(0, many).SelectMany(step => Enumerable.Range(0, adverts + 1).Select(advert => At(100 + (every * step) + (15 * advert))))]);

    private static Marks Marked(double share, params (TimeSpan Starts, TimeSpan Ends, SegmentKind Kind)[] segments)
        => new(SegmentDetectionState.Marked, share, segments);

    private static (TimeSpan Starts, TimeSpan Ends, SegmentKind Kind) Programme(double starts, double ends) => (At(starts), At(ends), SegmentKind.Programme);

    private static (TimeSpan Starts, TimeSpan Ends, SegmentKind Kind) Break(double starts, double ends) => (At(starts), At(ends), SegmentKind.Break);

    private readonly record struct Stretch(TimeSpan Starts, TimeSpan Ends);

    private readonly record struct Scene(TimeSpan At, double Score);

    private sealed record Observation
    {
        public IReadOnlyList<Stretch> Silences { get; init; } = [];

        public IReadOnlyList<Stretch> Pauses { get; init; } = [];

        public IReadOnlyList<Stretch> Blacks { get; init; } = [];

        public IReadOnlyList<Scene> Scenes { get; init; } = [];
    }

    private sealed record Marks(SegmentDetectionState State, double Share, IReadOnlyList<(TimeSpan Starts, TimeSpan Ends, SegmentKind Kind)> Segments);

    private sealed record Scenario(Observation Observed, TimeSpan Length, Marks Marks);
}

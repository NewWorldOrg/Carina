using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.TestSupport;

using static Carina.Domain.Tests.Unit.Segments.LearningWorld;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentLearningTests
{
    private const int Weeks = 5;

    [Fact(DisplayName = "the same recordings, catalog and labels give an identical candidate and the same figures, whatever order the recordings come in")]
    public void TheSameLabelsGiveTheSameCandidate()
    {
        (List<LearningRecording> recordings, List<CatalogSound> sounds) = Taught(Weeks, adverts: true);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);

        SegmentLearned once = Learn([.. recordings, judged], [.. sounds, .. heard]);
        SegmentLearned again = Learn([judged, .. Enumerable.Reverse(recordings)], [.. Enumerable.Reverse(heard), .. Enumerable.Reverse(sounds)]);

        Assert.Equal(once.Candidate, again.Candidate);
        Assert.Equal(Figures(once.Evaluation.Metrics), Figures(again.Evaluation.Metrics));
        Assert.Equal(Figures(once.InUse.Metrics), Figures(again.InUse.Metrics));
        Assert.Equal(once.Evaluation.Evidence, again.Evaluation.Evidence);
    }

    [Fact(DisplayName = "BR-CD-004: learning taken a step at a time comes to what learning in one piece makes, and a stop between steps throws the round away")]
    public void LearningTakenAStepAtATimeComesToTheSame()
    {
        (List<LearningRecording> recordings, List<CatalogSound> sounds) = Taught(Weeks);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        recordings.Add(judged);
        SegmentSearch search = new([SegmentThresholds.Initial], [0.1, 1], [10]);
        LearningCatalog catalog = new([.. sounds, .. heard], SeriesLinks.None);

        SegmentLearningRun run = SegmentLearning.Begin(recordings, catalog, InUse, search, Now);
        int steps = 1;

        while (!run.Step(CancellationToken.None))
        {
            steps++;
        }

        SegmentLearned stepped = run.Result();
        SegmentLearned whole = SegmentLearning.Learn(recordings, catalog, InUse, search, Now);
        SegmentLearningRun stopped = SegmentLearning.Begin(recordings, catalog, InUse, search, Now);
        stopped.Step(CancellationToken.None);

        Assert.Equal(4, steps);
        Assert.Equal(whole.Candidate, stepped.Candidate);
        Assert.Equal(Figures(whole.Evaluation.Metrics), Figures(stepped.Evaluation.Metrics));
        Assert.Equal(Figures(whole.InUse.Metrics), Figures(stepped.InUse.Metrics));
        Assert.Equal((whole.Verdict, whole.Evaluation.Evidence), (stepped.Verdict, stepped.Evaluation.Evidence));
        Assert.Throws<InvalidOperationException>(() => run.Step(CancellationToken.None));
        Assert.Throws<InvalidOperationException>(stopped.Result);
        Assert.Throws<OperationCanceledException>(() => stopped.Step(new CancellationToken(canceled: true)));
        Assert.Throws<OperationCanceledException>(() => SegmentLearning.Learn(recordings, catalog, InUse, search, Now, new CancellationToken(canceled: true)));
    }

    [Fact(DisplayName = "BR-CD-008: a recording judged is detected hearing none of the entries heard in it, by a model learned from the others alone, against what the catalog is sure of in it, and the version in use is judged the same way")]
    public void ARecordingIsJudgedWithoutItsOwnEntries()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        LearningCatalog catalog = new([.. sounds, .. heard], SeriesLinks.None);

        SegmentLearned learned = Learn([.. taught, judged], [.. sounds, .. heard]);
        SegmentModel apart = Learn(taught, sounds).Candidate;

        Assert.Equal(Figures(Metrics(Compared(judged, catalog, apart, hearing: false))), Figures(learned.Evaluation.Metrics));
        Assert.Equal(Figures(Metrics(Compared(judged, catalog, InUse.Model, hearing: false))), Figures(learned.InUse.Metrics));
        Assert.Equal(4, Compared(judged, catalog, apart, hearing: false).Truth.Boundaries.Count);
    }

    [Fact(DisplayName = "BR-CD-007: with the catalog weighing nothing, the folds learn adverts from the silence and the grid around those the catalog is sure of and find adverts with the catalog set aside, where the catalog's shares as features left every fold finding nothing")]
    public void TheFoldsFindAdvertsWithTheCatalogSetAside()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks, breakAdverts: 4);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);

        SegmentMetrics folds = Learn([.. taught, judged], [.. sounds, .. heard]).Evaluation.Metrics!;

        Assert.True(folds.BoundaryRecallWithin2s > 0);
        Assert.True(folds.BoundaryRecallWithin1s > 0);
        Assert.True(folds.Kinds.Single(kind => kind.Kind is SegmentKind.Break).Recall > 0);
    }

    [Fact(DisplayName = "BR-CD-007: with adverts as broadcast, a little under 15 seconds between the silences edits leave, the picture changing less than the threshold at them and a pause inside one, every version of four kinds made by hand finds the same adverts by their shape, the pause cutting none of them, as many boundaries as with adverts cut cleanly, and the folds find as many as with adverts cut cleanly")]
    public void TheVersionsMadeByHandFindAdvertsAsBroadcast()
    {
        (List<LearningRecording> clean, List<CatalogSound> cleanSounds) = Taught(Weeks, breakAdverts: 4, heardLongAgo: true);
        (List<LearningRecording> broadcast, List<CatalogSound> broadcastSounds) = Taught(Weeks, breakAdverts: 4, heardLongAgo: true, asBroadcast: true);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);

        SegmentLearned first = Learn([.. broadcast, judged], [.. broadcastSounds, .. heard], active: FourKindsInUse);
        SegmentLearned belowPauses = Learn([.. broadcast, judged], [.. broadcastSounds, .. heard], active: BelowPausesInUse);
        SegmentLearned anySeries = Learn([.. broadcast, judged], [.. broadcastSounds, .. heard], active: AnySeriesInUse);
        SegmentLearned dynamicSongs = Learn([.. broadcast, judged], [.. broadcastSounds, .. heard], active: DynamicSongsInUse);
        SegmentLearned pods = Learn([.. broadcast, judged], [.. broadcastSounds, .. heard], active: PodsInUse);
        SegmentLearned cleanly = Learn([.. clean, judged], [.. cleanSounds, .. heard], active: FourKindsInUse);

        Assert.True(first.InUse.Metrics!.BreakRecall > 0.5);
        Assert.Equal(cleanly.InUse.Metrics!.BoundaryRecallWithin1s, first.InUse.Metrics.BoundaryRecallWithin1s);
        Assert.Equal(cleanly.Evaluation.Metrics!.BoundaryRecallWithin1s, first.Evaluation.Metrics!.BoundaryRecallWithin1s);
        Assert.All(
            new[] { belowPauses, anySeries, dynamicSongs, pods },
            learned => Assert.Equal(
                (first.InUse.Metrics.BreakRecall, first.InUse.Metrics.BoundaryRecallWithin2s, first.InUse.Metrics.BoundaryRecallWithin1s),
                (learned.InUse.Metrics!.BreakRecall, learned.InUse.Metrics.BoundaryRecallWithin2s, learned.InUse.Metrics.BoundaryRecallWithin1s)));
    }

    [Fact(DisplayName = "BR-CD-008: the labels of an entry first heard after the recording judged started are not learned from in its fold, and the same entries heard long before are")]
    public void EntriesFirstHeardLaterAreSetAside()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        (List<LearningRecording> later, List<CatalogSound> heardLater) = Taught(3, fromWeek: Weeks + 1, blackAdverts: true);
        (List<LearningRecording> longAgo, List<CatalogSound> heardLongAgo) = Taught(3, fromWeek: Weeks + 1, blackAdverts: true, heardLongAgo: true);

        LearningCatalog catalogLater = new([.. sounds, .. heard, .. heardLater], SeriesLinks.None);
        LearningCatalog catalogLongAgo = new([.. sounds, .. heard, .. heardLongAgo], SeriesLinks.None);

        SegmentLearned without = Learn([.. taught, judged], [.. sounds, .. heard]);
        SegmentLearned withLater = Learn([.. taught, judged, .. later], [.. sounds, .. heard, .. heardLater]);
        SegmentLearned withLongAgo = Learn([.. taught, judged, .. longAgo], [.. sounds, .. heard, .. heardLongAgo]);

        Assert.Equal(
            Figures(Fold(judged, [.. taught, .. later], catalogLater, recording => later.Contains(recording) ? [] : catalogLater.HeardBy(recording.Id, recording.StartedAt))),
            Figures(withLater.Evaluation.Metrics));
        Assert.Equal(
            Figures(Fold(judged, [.. taught, .. longAgo], catalogLongAgo, recording => catalogLongAgo.HeardBy(recording.Id, recording.StartedAt))),
            Figures(withLongAgo.Evaluation.Metrics));
        Assert.Equal(Figures(without.Evaluation.Metrics), Figures(withLater.Evaluation.Metrics));
        Assert.NotEqual(
            FoldModel([.. taught, .. later], catalogLater, recording => later.Contains(recording) ? [] : catalogLater.HeardBy(recording.Id, recording.StartedAt)),
            FoldModel([.. taught, .. longAgo], catalogLongAgo, recording => catalogLongAgo.HeardBy(recording.Id, recording.StartedAt)));
        Assert.NotEqual(without.Candidate, withLater.Candidate);
    }

    [Fact(DisplayName = "BR-CD-006: learned from adverts the catalog is sure of with nothing that says programme, a fold gives every segment of the judged recording better than even chances of a break once the catalog is set aside; the programme by elimination keeps it from that, its pod the most likely break, and only what is shaped as an advert is a break either way")]
    public void TheProgrammeByEliminationKeepsAFoldFromTakingEverythingForABreak()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks, breakAdverts: 6, stings: false);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        LearningCatalog catalog = new([.. sounds, .. heard], SeriesLinks.None);
        RecordingPieces apart = SegmentDetector.Read(judged.Evidence, judged.Context.Hearing([]), OneSetting.Settings[0]);

        SegmentModel byElimination = FoldModel(taught, catalog, recording => catalog.HeardBy(recording.Id, recording.StartedAt));
        SegmentModel advertsAlone = FoldModel(taught, catalog, recording => catalog.HeardBy(recording.Id, recording.StartedAt), uncovered: false);
        SegmentPiece likeliest = apart.Pieces.MaxBy(piece => byElimination.Chances(piece.Features, apart.Station, apart.Series).Of(SegmentKind.Break))!;

        Assert.All(apart.Pieces, piece => Assert.True(advertsAlone.Chances(piece.Features, apart.Station, apart.Series).Of(SegmentKind.Break) > 0.5));
        Assert.Contains(apart.Pieces, piece => byElimination.Chances(piece.Features, apart.Station, apart.Series).Of(SegmentKind.Break) < 0.5);
        Assert.Equal(Breaks(SegmentDetector.DetectByModel(apart, byElimination)), Breaks(SegmentDetector.DetectByModel(apart, advertsAlone)));
        Assert.Equal([(120d, 150d)], Breaks(SegmentDetector.DetectByModel(apart, advertsAlone)));
        Assert.InRange(likeliest.Starts.TotalSeconds, 120, 135);
    }

    [Fact(DisplayName = "BR-CD-006: an advert aired for the first time in a recording and heard again in a later one is never the programme by elimination in the first, though the catalog did not know it when the first was made")]
    public void AFirstAiringIsNeverTheProgrammeByElimination()
    {
        (LearningRecording first, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        CatalogEntryId advert = CatalogEntryId.New();
        CatalogSound airedFirst = new(advert, TimeSpan.FromSeconds(30), [Heard(advert, Story, Weeks, 470, 30, first.Id), Heard(advert, Across, Weeks + 1, 300, 30)]);
        LearningCatalog catalog = new([.. heard, airedFirst], SeriesLinks.None);
        SegmentThresholds setting = OneSetting.Settings[0];
        IReadOnlyList<CatalogHeard> then = catalog.HeardBy(first.Id, first.StartedAt);

        SegmentModel learned = Learn([first], [.. heard, airedFirst]).Candidate;
        SegmentSample[] touchedNow = [.. Samples(first, catalog, then, setting, uncovered: true)];
        SegmentSample[] touchedThen = [.. Samples(first, catalog, then, setting, uncovered: true, touchingNow: false)];

        Assert.DoesNotContain(then, stretch => advert.Equals(stretch.Entry));
        Assert.Contains(catalog.HeardNow(first.Id), stretch => advert.Equals(stretch.Entry));
        Assert.Equal(SegmentRegression.Fit(touchedNow, setting, toward: InUse.Model).Model, learned);
        Assert.True(touchedThen.Count(sample => sample.Kind is SegmentKind.Programme) > touchedNow.Count(sample => sample.Kind is SegmentKind.Programme));
    }

    [Fact(DisplayName = "BR-CD-008: the recording judged is read again with its earlier episodes forgetting what they were taken to hold over an entry set aside for it, so an opening held out does not come back through them")]
    public void AHeldOutOpeningDoesNotComeBackThroughTheEarlierEpisodes()
    {
        RecordingId earlier = RecordingId.New();
        RecordingId judgedId = RecordingId.New();
        PastEpisode episode = new(
            earlier,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(Length - 30),
            [Span(0, 150, SegmentKind.Programme), Span(150, 235, SegmentKind.Opening), Span(235, Length, SegmentKind.Programme)]);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(judgedId, Weeks, past: [episode]);
        CatalogEntryId opening = CatalogEntryId.New();
        CatalogSound theme = new(opening, TimeSpan.FromSeconds(85), [Heard(opening, Story, Weeks - 1, 150, 85, earlier), Heard(opening, Story, Weeks, 150, 85, judgedId)]);
        LearningCatalog catalog = new([.. heard, theme], SeriesLinks.None);
        SegmentContext apart = judged.Context.Hearing([]);
        IReadOnlySet<CatalogEntryId> setAside = catalog.SetAsideFor(judgedId, judged.StartedAt);
        SegmentModel remembersOpenings = RemembersOpenings();
        SegmentModelVersion inUse = SegmentModelVersion.Rehydrate(2, SegmentModelVersionState.Active, false, remembersOpenings, InUse.TrainedAt, InUse.AdoptedAt, null, null, null);

        SegmentLearned learned = Learn([judged], [.. heard, theme], active: inUse);
        SegmentMetrics? forgetting = Metrics(Compared(judged, catalog, catalog.Forgetting(apart, setAside), remembersOpenings));
        SegmentMetrics? remembering = Metrics(Compared(judged, catalog, apart, remembersOpenings));

        Assert.Contains(opening, setAside);
        Assert.Equal(Figures(forgetting), Figures(learned.InUse.Metrics));
        Assert.True(remembering!.Kinds.Single(kind => kind.Kind is SegmentKind.Opening).Recall > forgetting!.Kinds.Single(kind => kind.Kind is SegmentKind.Opening).Recall);
    }

    [Fact(DisplayName = "BR-CD-008: in a fold, another recording read again without the entries set aside is labelled against the version in use's detection of it read without them too, so an opening it took only through the recording judged keeps no programme from being learned, whichever setting is tried first")]
    public void AFoldLabelsAgainstTheVersionInUseReadWithoutWhatIsSetAside()
    {
        RecordingId earlierId = RecordingId.New();
        RecordingId judgedId = RecordingId.New();
        RecordingId laterId = RecordingId.New();
        SegmentSpan[] opened = [Span(0, 150, SegmentKind.Programme), Span(150, 250, SegmentKind.Opening), Span(250, Length, SegmentKind.Programme)];
        (LearningRecording judged, List<CatalogSound> heard) = Judged(judgedId, Weeks, past: [new PastEpisode(earlierId, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(Length - 30), opened)]);
        ViewerAction skipped = new(Story.Episode(Weeks + 1).RecordingStartedAt.AddDays(1), ViewerActionKind.Skipped, SegmentKind.Opening, TimeSpan.FromSeconds(365), TimeSpan.FromSeconds(450), 2);
        (LearningRecording later, List<CatalogSound> heardLater) = Judged(laterId, Weeks + 1, [skipped], [new PastEpisode(judgedId, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(Length - 30), opened)]);
        CatalogEntryId theme = CatalogEntryId.New();
        CatalogEntryId shared = CatalogEntryId.New();
        CatalogEntryId knownBefore = CatalogEntryId.New();
        CatalogSound[] sounds =
        [
            .. heard,
            .. heardLater,
            new(knownBefore, TimeSpan.FromSeconds(15), [Heard(knownBefore, Story, Weeks + 1, 135, 15, laterId), Heard(knownBefore, Across, Weeks - 2, 300, 15)]),
            new(theme, TimeSpan.FromSeconds(100), [Heard(theme, Story, Weeks, 150, 100, judgedId), Heard(theme, StoryEarlier, Weeks, 150, 100)]),
            new(shared, TimeSpan.FromSeconds(15), [Heard(shared, Story, Weeks, 120, 15, judgedId), Heard(shared, Story, Weeks + 1, 120, 15, laterId), Heard(shared, Across, Weeks, 260, 15)]),
        ];
        LearningCatalog catalog = new(sounds, SeriesLinks.None);
        SegmentModelVersion inUse = SegmentModelVersion.Rehydrate(2, SegmentModelVersionState.Active, false, RemembersOpenings(), InUse.TrainedAt, InUse.AdoptedAt, null, null, null);

        SegmentLearned learned = Learn([judged, later], sounds, active: inUse);
        string forgetting = Figures(Folds([judged, later], catalog, inUse, forgetting: true));
        string remembering = Figures(Folds([judged, later], catalog, inUse, forgetting: false));

        Assert.Equal(forgetting, Figures(learned.Evaluation.Metrics));
        Assert.NotEqual(remembering, forgetting);

        SegmentLearned looseFirst = Learn([judged, later], sounds, new SegmentSearch([SegmentThresholds.Initial], [0.1, 1e6], [10]), inUse);
        SegmentLearned tightFirst = Learn([judged, later], sounds, new SegmentSearch([SegmentThresholds.Initial], [1e6, 0.1], [10]), inUse);
        SegmentLearned tight = Learn([judged, later], sounds, new SegmentSearch([SegmentThresholds.Initial], [1e6], [10]), inUse);

        Assert.NotEqual(Figures(learned.Evaluation.Metrics), Figures(tight.Evaluation.Metrics));
        Assert.Equal(looseFirst.Candidate, tightFirst.Candidate);
        Assert.Equal(Figures(looseFirst.Evaluation.Metrics), Figures(tightFirst.Evaluation.Metrics));
    }

    [Fact(DisplayName = "BR-CD-008: the earliest recording judged, every other entry first heard after it, is detected by a model with nothing to learn from, and the round still comes to a result")]
    public void AFoldWithNothingToLearnFromStillJudges()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks, adverts: true);

        SegmentLearned learned = Learn(taught, sounds);

        Assert.Equal(new EvaluationEvidence(Weeks, Weeks * 2, null), learned.Evaluation.Evidence);
        Assert.NotNull(learned.Evaluation.Metrics);
        Assert.Equal(AdoptionVerdict.TooLittleEvidence, learned.Verdict);
    }

    [Fact(DisplayName = "BR-CD-007: with openings labelled the candidate tells four kinds apart and finds an opening the catalog hears, and the version in use, telling two, finds none of those the catalog is sure of")]
    public void OpeningsLabelledMakeAFourKindCandidate()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks, openings: true);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks, opening: true);
        LearningCatalog catalog = new([.. sounds, .. heard], SeriesLinks.None);

        SegmentLearned learned = Learn([.. taught, judged], [.. sounds, .. heard]);

        Assert.Equal(4, learned.Candidate.Kinds);
        Assert.Single(Themes(Compared(judged, catalog, learned.Candidate, hearing: true).Shown));
        Assert.Equal(new KindMetrics(SegmentKind.Opening, 0), learned.InUse.Metrics!.Kinds.Single(kind => kind.Kind is SegmentKind.Opening));
        Assert.NotNull(learned.Evaluation.Metrics!.Kinds.Single(kind => kind.Kind is SegmentKind.Opening).Recall);
    }

    [Fact(DisplayName = "A-051: a round with no opening or ending labelled keeps the opening and the ending of the four-kind version in use as they are, learns only the break, and finds the same opening on a recording the catalog hears one in")]
    public void ARoundWithNoOpeningLabelledKeepsTheVersionsOpening()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        (LearningRecording opened, List<CatalogSound> opening) = Judged(RecordingId.New(), Weeks + 1, opening: true);
        LearningCatalog catalog = new([.. sounds, .. heard, .. opening], SeriesLinks.None);
        SegmentModel inUse = FourKindsInUse.Model;

        SegmentLearned learned = Learn([.. taught, judged], [.. sounds, .. heard], active: FourKindsInUse);
        SegmentModel candidate = learned.Candidate;

        Assert.Equal(4, candidate.Kinds);
        Assert.Equal(inUse.Weights.Classes[SegmentKind.Opening], candidate.Weights.Classes[SegmentKind.Opening]);
        Assert.Equal(inUse.Weights.Classes[SegmentKind.Ending], candidate.Weights.Classes[SegmentKind.Ending]);
        Assert.All(
            [SegmentFeature.PastOpeningShare, SegmentFeature.PastEndingShare],
            name => Assert.Equal(inUse.Standardisation[name], candidate.Standardisation[name]));
        Assert.NotEqual(inUse.Weights.Classes[SegmentKind.Break], candidate.Weights.Classes[SegmentKind.Break]);
        Assert.Equal(Themes(Compared(opened, catalog, inUse, hearing: true).Shown), Themes(Compared(opened, catalog, candidate, hearing: true).Shown));
        Assert.Single(Themes(Compared(opened, catalog, candidate, hearing: true).Shown));
    }

    [Fact(DisplayName = "A-051: a round with openings labelled and no ending learns the opening afresh and keeps the ending of the four-kind version in use as it is")]
    public void ARoundWithOpeningsLabelledLearnsTheOpeningAfresh()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks, openings: true);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks, opening: true);

        SegmentLearned learned = Learn([.. taught, judged], [.. sounds, .. heard], active: FourKindsInUse);

        Assert.Equal(4, learned.Candidate.Kinds);
        Assert.NotEqual(FourKindsInUse.Model.Weights.Classes[SegmentKind.Opening], learned.Candidate.Weights.Classes[SegmentKind.Opening]);
        Assert.Equal(FourKindsInUse.Model.Weights.Classes[SegmentKind.Ending], learned.Candidate.Weights.Classes[SegmentKind.Ending]);
        Assert.Equal(FourKindsInUse.Model.Standardisation[SegmentFeature.PastEndingShare], learned.Candidate.Standardisation[SegmentFeature.PastEndingShare]);
    }

    [Fact(DisplayName = "the candidate is pulled towards the version in use: pulled far harder than its labels pull, each of its weights scores its feature as the version in use does, and a weight that version does not have is nothing")]
    public void TheCandidateIsPulledTowardsTheVersionInUse()
    {
        (List<LearningRecording> taught, List<CatalogSound> sounds) = Taught(Weeks, openings: true);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks, opening: true);
        SegmentModel inUse = FourKindsInUse.Model;

        SegmentModel candidate = Learn([.. taught, judged], [.. sounds, .. heard], new SegmentSearch([SegmentThresholds.Initial], [1e7], [1e7]), FourKindsInUse).Candidate;

        Assert.Equal(4, candidate.Kinds);

        foreach ((SegmentKind kind, SegmentClassWeights weights) in candidate.Weights.Classes)
        {
            foreach ((string name, double weight) in weights.Features)
            {
                double expected = inUse.Weights.Classes[kind].Features.TryGetValue(name, out double given) ? given / inUse.Standardisation[name].Sd : 0;

                Assert.Equal(expected, weight / candidate.Standardisation[name].Sd, 4);
            }
        }
    }

    [Fact(DisplayName = "the version in use is judged on the same recordings beside the skips viewers made with its buttons in the last seven days, a candidate has offered none, and the evidence counts the recordings the catalog is sure of an advert in")]
    public void TheVersionInUseIsJudgedOnTheSameRecordings()
    {
        (List<LearningRecording> recordings, List<CatalogSound> sounds) = Taught(Weeks);
        ViewerAction[] actions =
        [
            .. Enumerable.Range(0, 8).Select(at => new ViewerAction(Now.AddDays(-1).AddMinutes(at), ViewerActionKind.Skipped, SegmentKind.Break, TimeSpan.FromSeconds(121), TimeSpan.FromSeconds(150), 1)),
            new ViewerAction(Now.AddDays(-1).AddMinutes(9), ViewerActionKind.Returned, SegmentKind.Break, TimeSpan.FromSeconds(160), TimeSpan.FromSeconds(140), 1),
            new ViewerAction(Now.AddDays(-9), ViewerActionKind.Skipped, SegmentKind.Break, TimeSpan.FromSeconds(121), TimeSpan.FromSeconds(150), 1),
        ];
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks, actions);

        SegmentLearned learned = Learn([.. recordings, judged], [.. sounds, .. heard]);

        Assert.Equal((0.125, 8), (learned.InUse.Metrics!.ReturnedAfterSkipShare!.Value, learned.InUse.Metrics.Skips));
        Assert.Equal((null, 0), (learned.Evaluation.Metrics!.ReturnedAfterSkipShare, learned.Evaluation.Metrics.Skips));
        Assert.Equal(new EvaluationEvidence(1, 4, Now.AddDays(-1).AddMinutes(9)), learned.Evaluation.Evidence);
        Assert.Equal(learned.Evaluation.Evidence, learned.InUse.Evidence);
        StationMetrics station = Assert.Single(learned.Evaluation.Stations);
        Assert.Equal((Story.Episode(0).NetworkId, Story.Episode(0).ServiceId, 1), (station.NetworkId, station.ServiceId, station.Recordings));
        Assert.Equal(Figures(learned.Evaluation.Metrics), Figures(station.Metrics));
        Assert.Equal(AdoptionVerdict.TooLittleEvidence, learned.Verdict);
    }

    [Fact(DisplayName = "BR-CV-004: seeks past a pod the catalog does not hear, read against the version in use, label its adverts breaks at a tenth and nothing else, the candidate takes them for breaks more readily, and the evidence counts labels up to the latest of them")]
    public void SeeksPastAPodAreLearnedFrom()
    {
        (List<LearningRecording> recordings, List<CatalogSound> taught) = Taught(Weeks, breakAdverts: 3);
        CatalogSound[] sounds = Unheard(taught, recordings, 379, 411);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        DateTime sought = Now.AddDays(-1);
        LearningRecording[] seeking = [.. recordings.Select(recording => Seeking(recording, Seek(sought, 375, 431)))];
        LearningCatalog catalog = new([.. sounds, .. heard], SeriesLinks.None);

        SegmentSearch pulled = new([SegmentThresholds.Initial], [SegmentSearch.Default.Lambdas[0]], [10]);
        SegmentLearned without = Learn([.. recordings, judged], [.. sounds, .. heard], pulled);
        SegmentLearned with = Learn([.. seeking, judged], [.. sounds, .. heard], pulled);
        (RecordingPieces read, SegmentContext context, ViewerSeeks seeks) = AsTheRoundReads(seeking[2], catalog);
        IReadOnlyList<SegmentLabel?> labels = SegmentLabels.Of(read.Pieces, context, [], seeks: seeks);
        SegmentPiece[] pod = [.. read.Pieces.Where(piece => piece.Starts >= TimeSpan.FromSeconds(380) && piece.Ends <= TimeSpan.FromSeconds(425))];

        Assert.Equal((TimeSpan.FromSeconds(380), TimeSpan.FromSeconds(425)), (Assert.Single(seeks.Spans).Starts, seeks.Spans[0].Ends));
        Assert.Equal(3, pod.Length);
        Assert.Equal(
            [.. read.Pieces.Select(piece => pod.Contains(piece) ? new SegmentLabel(SegmentKind.Break, ViewerSeeks.MostWeight, SegmentLabelSource.Viewer) : null)],
            labels.Select(label => label?.Source is SegmentLabelSource.Viewer ? label : null));
        Assert.True(BreakChance(with.Candidate, read, pod) > BreakChance(without.Candidate, read, pod));
        Assert.Equal(sought, with.Evaluation.Evidence.LabelsUntil);
    }

    [Fact(DisplayName = "BR-CV-004: seeks over cuts in the programme that are not an advert's lengths apart, the version in use finding the programme there, label nothing and leave the candidate as it is")]
    public void SeeksOverTheProgrammeTeachNothing()
    {
        (List<LearningRecording> recordings, List<CatalogSound> sounds) = Taught(Weeks, breakAdverts: 3);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        LearningRecording[] seeking = [.. recordings.Select(recording => Seeking(recording, Seek(Now.AddDays(-1), 248, 289)))];
        LearningCatalog catalog = new([.. sounds, .. heard], SeriesLinks.None);

        SegmentLearned without = Learn([.. recordings, judged], [.. sounds, .. heard]);
        SegmentLearned with = Learn([.. seeking, judged], [.. sounds, .. heard]);
        (RecordingPieces read, SegmentContext context, ViewerSeeks seeks) = AsTheRoundReads(seeking[2], catalog);

        SeekSpan span = Assert.Single(seeks.Spans);
        Assert.Equal((TimeSpan.FromSeconds(250), TimeSpan.FromSeconds(287), false), (span.Starts, span.Ends, span.OverAdverts));
        Assert.Null(ViewerSeeks.KindOf(span, context.Catalog));
        Assert.Equal(without.Candidate, with.Candidate);
    }

    private static CatalogSound[] Unheard(List<CatalogSound> sounds, List<LearningRecording> recordings, double from, double to)
        =>
        [
            .. sounds.Where(sound => !sound.Occurrences.Any(placed => recordings.Any(recording => recording.Id.Equals(placed.Occurrence.RecordingId))
                                                                     && placed.Occurrence.StartsAt >= TimeSpan.FromSeconds(from)
                                                                     && placed.Occurrence.StartsAt <= TimeSpan.FromSeconds(to))),
        ];

    private static ViewerSeek Seek(DateTime at, double from, double to) => new(at, SeekAction.Forward, SeekMeans.Bar, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));

    private static LearningRecording Seeking(LearningRecording recording, ViewerSeek seek)
        => new(recording.Id, recording.StartedAt, recording.Evidence, recording.Context, recording.Actions, [seek]);

    private static (RecordingPieces Read, SegmentContext Context, ViewerSeeks Seeks) AsTheRoundReads(LearningRecording recording, LearningCatalog catalog)
    {
        IReadOnlyList<CatalogHeard> heard = catalog.HeardBy(recording.Id, recording.StartedAt);
        SegmentContext context = recording.Context.Hearing(heard);
        RecordingPieces inUse = SegmentDetector.Read(recording.Evidence, context, InUse.Thresholds);
        ViewerSeeks seeks = ViewerSeeks.Read(recording.Seeks, inUse);
        RecordingPieces read = SegmentDetector.Read(
            recording.Evidence,
            recording.Context.Hearing([.. heard.Select(stretch => new CatalogHeard(stretch.Starts, stretch.Ends, stretch.Kind, stretch.Occurrences, stretch.Series, stretch.Stations, entry: stretch.Entry))]),
            InUse.Thresholds);

        return (read, context, seeks);
    }

    private static double BreakChance(SegmentModel model, RecordingPieces read, SegmentPiece[] pieces)
        => pieces.Average(piece => model.Chances(piece.Features, read.Station, read.Series).Of(SegmentKind.Break));

    [Fact(DisplayName = "a version chosen by hand stays in use whatever a round of learning makes")]
    public void AVersionChosenByHandStaysWhateverIsLearned()
    {
        (List<LearningRecording> recordings, List<CatalogSound> sounds) = Taught(Weeks);
        (LearningRecording judged, List<CatalogSound> heard) = Judged(RecordingId.New(), Weeks);
        SegmentModelVersion chosen = SegmentModelVersion.Rehydrate(2, SegmentModelVersionState.Active, true, HandMadeModels.First, InUse.TrainedAt, InUse.AdoptedAt, null, InUse.AdoptedAt, null);

        SegmentLearned learned = SegmentLearning.Learn([.. recordings, judged], new LearningCatalog([.. sounds, .. heard], SeriesLinks.None), chosen, OneSetting, Now);

        Assert.Equal(AdoptionVerdict.ChosenByHand, learned.Verdict);
        Assert.NotNull(learned.Evaluation.Metrics);
    }

    [Theory(DisplayName = "BR-CD-008: the search keeps the setting that finds the most boundaries, those of openings and endings a setting pulled flat loses, wherever among the settings it is tried")]
    [InlineData(1e6, 0.1)]
    [InlineData(0.1, 1e6)]
    public void TheSearchKeepsTheSettingThatFindsTheMost(double first, double second)
    {
        (List<LearningRecording> mystery, List<CatalogSound> heardInMystery) = ThemeWorld.Episodes(ThemeWorld.Mystery, 2);
        (List<LearningRecording> voyage, List<CatalogSound> heardInVoyage) = ThemeWorld.Episodes(ThemeWorld.Voyage, 2);
        (List<LearningRecording> garden, List<CatalogSound> heardInGarden) = ThemeWorld.Episodes(ThemeWorld.Garden, 2);
        List<LearningRecording> recordings = [.. mystery, .. voyage, .. garden];
        LearningCatalog catalog = new([.. heardInMystery, .. heardInVoyage, .. heardInGarden], SeriesLinks.None);
        SegmentThresholds setting = ThemeWorld.OneSetting.Settings[0];

        SegmentLearned learned = SegmentLearning.Learn(recordings, catalog, WeighingNothingInUse, new SegmentSearch([setting], [first, second], [10]), ThemeWorld.Now);
        SegmentLearned pulledFlat = SegmentLearning.Learn(recordings, catalog, WeighingNothingInUse, new SegmentSearch([setting], [1e6], [10]), ThemeWorld.Now);
        SegmentLearned free = SegmentLearning.Learn(recordings, catalog, WeighingNothingInUse, new SegmentSearch([setting], [0.1], [10]), ThemeWorld.Now);

        Assert.Equal(0.1, learned.Candidate.Thresholds.Lambda);
        Assert.Equal(Figures(free.Evaluation.Metrics), Figures(learned.Evaluation.Metrics));
        Assert.True(free.Evaluation.Metrics!.BoundaryRecallWithin2s > pulledFlat.Evaluation.Metrics!.BoundaryRecallWithin2s);
    }

    [Fact(DisplayName = "with no recording the catalog is sure of anything in, only the first setting is learned, nothing is judged and the evidence is too little")]
    public void WithNothingJudgedTheFirstSettingIsLearned()
    {
        (List<LearningRecording> recordings, List<CatalogSound> sounds) = Taught(Weeks);

        SegmentLearned learned = Learn(recordings, sounds, SegmentSearch.Default);

        Assert.Equal(SegmentSearch.Default.Settings[0], learned.Candidate.Thresholds);
        Assert.Null(learned.Evaluation.Metrics);
        Assert.Null(learned.InUse.Metrics);
        Assert.Empty(learned.Evaluation.Stations);
        Assert.Equal(new EvaluationEvidence(0, 0, null), learned.Evaluation.Evidence);
        Assert.Equal(AdoptionVerdict.TooLittleEvidence, learned.Verdict);
    }

    [Fact(DisplayName = "the default search tries nine readings with nine pulls each, the initial reading first")]
    public void TheDefaultSearchStartsFromTheInitialSetting()
    {
        SegmentThresholds initial = SegmentThresholds.Initial;

        Assert.Equal(81, SegmentSearch.Default.Settings.Count);
        Assert.Equal(
            new SegmentThresholds(initial.SilenceDbfs, initial.BlackLevel, initial.SceneChange, initial.GridToleranceSec, initial.GridPenalty, SegmentSearch.Default.Lambdas[0], initial.LambdaStation, initial.LambdaSeries),
            SegmentSearch.Default.Settings[0]);
        Assert.Equal(9, SegmentSearch.Default.Settings.Select(setting => (setting.SilenceDbfs, setting.BlackLevel, setting.SceneChange, setting.GridToleranceSec)).Distinct().Count());
    }

    private static (TimeSpan Starts, TimeSpan Ends, SegmentKind Kind)[] Themes(IReadOnlyList<SegmentSpan> shown)
        => [.. shown.Where(span => span.Kind is SegmentKind.Opening or SegmentKind.Ending).Select(span => (span.Starts, span.Ends, span.Kind))];

    private static SegmentComparison Compared(LearningRecording recording, LearningCatalog catalog, SegmentModel model, bool hearing)
        => new(
            recording.Context.NetworkId,
            recording.Context.ServiceId,
            CatalogTruth.Of(catalog.HeardNow(recording.Id), recording.Evidence),
            ModelDetection.Of(recording.Evidence, recording.Context.Hearing(hearing ? catalog.HeardBy(recording.Id, recording.StartedAt) : []), model));

    private static SegmentMetrics? Metrics(SegmentComparison compared) => SegmentMetrics.Of([compared], SkipReturns.None);

    private static SegmentModel RemembersOpenings()
    {
        SegmentModel first = HandMadeModels.FirstOfFourKinds;
        Dictionary<SegmentKind, SegmentClassWeights> classes = new(first.Weights.Classes)
        {
            [SegmentKind.Opening] = new(-6.0, new Dictionary<string, double> { [SegmentFeature.PastOpeningShare] = 8.0 }),
        };

        return new SegmentModel(new SegmentWeights(classes), first.StationOffsets, first.SeriesOffsets, first.Thresholds, first.Standardisation);
    }

    private static SegmentComparison Compared(LearningRecording recording, LearningCatalog catalog, SegmentContext context, SegmentModel model)
        => new(
            recording.Context.NetworkId,
            recording.Context.ServiceId,
            CatalogTruth.Of(catalog.HeardNow(recording.Id), recording.Evidence),
            ModelDetection.Of(recording.Evidence, context, model));

    private static SegmentMetrics? Fold(
        LearningRecording judged,
        IReadOnlyList<LearningRecording> others,
        LearningCatalog catalog,
        Func<LearningRecording, IReadOnlyList<CatalogHeard>> labelledBy,
        bool uncovered = true)
    {
        SegmentThresholds setting = OneSetting.Settings[0];
        SegmentModel model = FoldModel(others, catalog, labelledBy, uncovered);
        SegmentDetection detection = SegmentDetector.DetectByModel(SegmentDetector.Read(judged.Evidence, judged.Context.Hearing([]), setting), model);

        return Metrics(new SegmentComparison(
            judged.Context.NetworkId,
            judged.Context.ServiceId,
            CatalogTruth.Of(catalog.HeardNow(judged.Id), judged.Evidence),
            detection));
    }

    private static SegmentMetrics? Folds(IReadOnlyList<LearningRecording> recordings, LearningCatalog catalog, SegmentModelVersion inUse, bool forgetting)
    {
        SegmentThresholds setting = OneSetting.Settings[0];
        List<SegmentComparison> compared = [];

        foreach (LearningRecording judged in recordings)
        {
            IReadOnlySet<CatalogEntryId> setAside = catalog.SetAsideFor(judged.Id, judged.StartedAt);
            SegmentSample[] samples =
            [
                .. recordings.Where(other => other != judged).SelectMany(other =>
                {
                    IReadOnlyList<CatalogHeard> heard = catalog.HeardBy(other.Id, other.StartedAt);
                    bool readAgain = heard.Any(stretch => stretch.Entry is CatalogEntryId entry && setAside.Contains(entry));
                    IReadOnlySet<CatalogEntryId> without = readAgain ? setAside : new HashSet<CatalogEntryId>();
                    SegmentContext context = other.Context.Hearing([.. heard.Where(stretch => stretch.Entry is not CatalogEntryId entry || !without.Contains(entry))]);
                    SegmentContext unsure = other.Context.Hearing([.. heard.Select(stretch => new CatalogHeard(stretch.Starts, stretch.Ends, stretch.Kind, stretch.Occurrences, stretch.Series, stretch.Stations, entry: stretch.Entry))]);
                    SegmentContext seen = forgetting && readAgain ? catalog.Forgetting(context, without) : other.Context.Hearing(heard);
                    SegmentDetection detected = SegmentDetector.DetectByModel(SegmentDetector.Read(other.Evidence, seen, inUse.Thresholds), inUse.Model);

                    return SegmentSamples.Of(SegmentDetector.Read(other.Evidence, unsure, setting), context, other.Actions, catalog.HeardNow(other.Id), inUse: detected);
                }),
            ];
            SegmentModel model = SegmentRegression.Fit(samples, setting, kept: inUse.Model, toward: inUse.Model).Model;
            SegmentContext apart = catalog.Forgetting(judged.Context.Hearing([.. catalog.HeardBy(judged.Id, judged.StartedAt).Where(stretch => stretch.Entry is not CatalogEntryId entry || !setAside.Contains(entry))]), setAside);

            compared.Add(new SegmentComparison(judged.Context.NetworkId, judged.Context.ServiceId, CatalogTruth.Of(catalog.HeardNow(judged.Id), judged.Evidence), SegmentDetector.DetectByModel(SegmentDetector.Read(judged.Evidence, apart, setting), model)));
        }

        return SegmentMetrics.Of(compared, SkipReturns.None);
    }

    private static SegmentModel FoldModel(
        IReadOnlyList<LearningRecording> others,
        LearningCatalog catalog,
        Func<LearningRecording, IReadOnlyList<CatalogHeard>> labelledBy,
        bool uncovered = true)
    {
        SegmentThresholds setting = OneSetting.Settings[0];

        return SegmentRegression.Fit([.. others.SelectMany(recording => Samples(recording, catalog, labelledBy(recording), setting, uncovered))], setting).Model;
    }

    private static IEnumerable<SegmentSample> Samples(
        LearningRecording recording,
        LearningCatalog catalog,
        IReadOnlyList<CatalogHeard> labelledBy,
        SegmentThresholds setting,
        bool uncovered,
        bool touchingNow = true)
    {
        IReadOnlyList<CatalogHeard> heard = catalog.HeardBy(recording.Id, recording.StartedAt);
        SegmentContext unsure = recording.Context.Hearing([.. heard.Select(stretch => new CatalogHeard(stretch.Starts, stretch.Ends, stretch.Kind, stretch.Occurrences, stretch.Series, stretch.Stations, entry: stretch.Entry))]);
        RecordingPieces read = SegmentDetector.Read(recording.Evidence, unsure, setting);
        SegmentContext labelling = recording.Context.Hearing(labelledBy);
        IReadOnlyList<CatalogHeard> touching = touchingNow ? catalog.HeardNow(recording.Id) : heard;
        IReadOnlyList<SegmentLabel?> labels = SegmentLabels.Of(read.Pieces, labelling, recording.Actions, touching);
        IReadOnlyList<SegmentLabel?> joined = SegmentLabels.OfJoined(read.Joined, labelling, recording.Actions);

        return read.Pieces
            .Zip(labels)
            .Concat(read.Joined.Select(whole => whole.Piece).Zip(joined))
            .Where(pair => pair.Second is not null && (uncovered || pair.Second.Source is not SegmentLabelSource.Uncovered))
            .Select(pair => new SegmentSample(pair.First.Features, read.Station, read.Series, pair.Second!.Kind, pair.Second.Weight));
    }

    [Fact(DisplayName = "BR-CD-006: learned from the openings and the endings the catalog hears in two series, the candidate finds those of the first episode of a third series, which the catalog hears nothing of and no earlier episode tells, where the version that knew them only from earlier episodes finds none, and leaves the insert song and the adverts beside the opening as they are")]
    public void TheOpeningAndTheEndingAreLearnedForAnySeries()
    {
        (List<LearningRecording> mystery, List<CatalogSound> heardInMystery) = ThemeWorld.Episodes(ThemeWorld.Mystery, 2);
        (List<LearningRecording> voyage, List<CatalogSound> heardInVoyage) = ThemeWorld.Episodes(ThemeWorld.Voyage, 2);
        (List<LearningRecording> garden, List<CatalogSound> heardInGarden) = ThemeWorld.Episodes(ThemeWorld.Garden, 1);

        SegmentModel candidate = ThemeWorld.Learn([.. mystery, .. voyage], [.. heardInMystery, .. heardInVoyage], HandMadeModels.FourKindsBelowPauses).Candidate;
        SegmentDetection first = ThemeWorld.Unheard(garden[0], candidate);

        Assert.DoesNotContain(heardInGarden, sound => sound.Length.TotalSeconds is ThemeWorld.ThemeLasts);
        Assert.Equal(4, candidate.Kinds);
        Assert.Equal(
            [(ThemeWorld.OpeningStarts, ThemeWorld.OpeningStarts + ThemeWorld.ThemeLasts, SegmentKind.Opening), (ThemeWorld.EndingStarts, ThemeWorld.EndingStarts + ThemeWorld.ThemeLasts, SegmentKind.Ending)],
            ThemeWorld.Themes(first));
        Assert.Contains(first.Segments, span => span.Kind is SegmentKind.Break && span.Starts.TotalSeconds is ThemeWorld.OpeningStarts + ThemeWorld.ThemeLasts);
        Assert.Empty(ThemeWorld.Themes(ThemeWorld.Unheard(garden[0], HandMadeModels.FourKindsBelowPauses)));
    }

    [Fact(DisplayName = "BR-CD-008: a series' opening and ending held out are judged by what the other series taught, so the figures of the opening and the ending say how the first episode of a series is found; the version made by hand for any series finds them as well, and the breaks as the version hearing silence from -55 dBFS does")]
    public void ThemesHeldOutAreFoundByWhatOtherSeriesTaught()
    {
        (List<LearningRecording> mystery, List<CatalogSound> heardInMystery) = ThemeWorld.Episodes(ThemeWorld.Mystery, 2);
        (List<LearningRecording> voyage, List<CatalogSound> heardInVoyage) = ThemeWorld.Episodes(ThemeWorld.Voyage, 2);
        (List<LearningRecording> garden, List<CatalogSound> heardInGarden) = ThemeWorld.Episodes(ThemeWorld.Garden, 2);
        List<LearningRecording> recordings = [.. mystery, .. voyage, .. garden];
        List<CatalogSound> sounds = [.. heardInMystery, .. heardInVoyage, .. heardInGarden];

        SegmentLearned forAnySeries = ThemeWorld.Learn(recordings, sounds, HandMadeModels.FourKindsInAnySeries);
        SegmentLearned belowPauses = ThemeWorld.Learn(recordings, sounds, HandMadeModels.FourKindsBelowPauses);

        Assert.All([forAnySeries.Evaluation.Metrics!, forAnySeries.InUse.Metrics!], metrics =>
        {
            Assert.True(Recall(metrics, SegmentKind.Opening) > 0.95);
            Assert.True(Recall(metrics, SegmentKind.Ending) > 0.95);
        });
        Assert.Equal((0, 0), (Recall(belowPauses.InUse.Metrics!, SegmentKind.Opening), Recall(belowPauses.InUse.Metrics!, SegmentKind.Ending)));
        Assert.True(Recall(belowPauses.Evaluation.Metrics!, SegmentKind.Opening) > 0);
        Assert.Equal(belowPauses.InUse.Metrics!.BreakRecall, forAnySeries.InUse.Metrics!.BreakRecall);
        Assert.True(forAnySeries.InUse.Metrics.BoundaryRecallWithin1s > belowPauses.InUse.Metrics.BoundaryRecallWithin1s);
    }

    [Fact(DisplayName = "BR-CD-007: an opening and an ending of a minute and a half exactly between two silent cuts, with no logo to tell by, are found in a first episode by the version for any series, and are breaks for no version, a minute and a half being longer than an advert")]
    public void ThemesOfAMinuteAndAHalfAreNoBreaks()
    {
        (List<LearningRecording> garden, _) = ThemeWorld.Episodes(ThemeWorld.Garden, 1, lasts: 90);

        SegmentDetection belowPauses = ThemeWorld.Unheard(garden[0], HandMadeModels.FourKindsBelowPauses);

        Assert.Equal(
            [(ThemeWorld.OpeningStarts, ThemeWorld.OpeningStarts + 90, SegmentKind.Opening), (ThemeWorld.EndingStarts, ThemeWorld.EndingStarts + 90, SegmentKind.Ending)],
            ThemeWorld.Themes(ThemeWorld.Unheard(garden[0], HandMadeModels.FourKindsInAnySeries)));
        Assert.DoesNotContain(belowPauses.Segments, span => span.Kind is SegmentKind.Break && span.Starts.TotalSeconds < ThemeWorld.OpeningStarts + 90 && span.Ends.TotalSeconds > ThemeWorld.OpeningStarts);
        Assert.DoesNotContain(belowPauses.Segments, span => span.Kind is SegmentKind.Break && span.Starts.TotalSeconds < ThemeWorld.EndingStarts + 90 && span.Ends.TotalSeconds > ThemeWorld.EndingStarts);
    }

    [Fact(DisplayName = "BR-CD-007: an ending whose loudness ranges over 7 decibels is found in a first episode by the version that centres the loudness range on 10 dB, where the version for any series takes it for the programme, and both find the steady opening")]
    public void AnEndingWhoseLoudnessMovesIsFound()
    {
        (List<LearningRecording> garden, _) = ThemeWorld.Episodes(ThemeWorld.Garden, 1, movingEnding: true);

        Assert.Equal(
            [(ThemeWorld.OpeningStarts, ThemeWorld.OpeningStarts + ThemeWorld.ThemeLasts, SegmentKind.Opening), (ThemeWorld.EndingStarts, ThemeWorld.EndingStarts + ThemeWorld.ThemeLasts, SegmentKind.Ending)],
            ThemeWorld.Themes(ThemeWorld.Unheard(garden[0], HandMadeModels.FourKindsWithDynamicSongs)));
        Assert.Equal([(ThemeWorld.OpeningStarts, ThemeWorld.OpeningStarts + ThemeWorld.ThemeLasts, SegmentKind.Opening)], ThemeWorld.Themes(ThemeWorld.Unheard(garden[0], HandMadeModels.FourKindsInAnySeries)));
    }

    private static double? Recall(SegmentMetrics metrics, SegmentKind kind) => metrics.Kinds.Single(measured => measured.Kind == kind).Recall;

    private static (double Starts, double Ends)[] Breaks(SegmentDetection detection)
        => [.. detection.Segments.Where(span => span.Kind is SegmentKind.Break).Select(span => (span.Starts.TotalSeconds, span.Ends.TotalSeconds))];
}

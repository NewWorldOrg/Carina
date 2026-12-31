using Carina.Api.Responder.Segments;
using Carina.Api.Services;
using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Api.Tests.Unit.App.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentStatusResponderTests
{
    private static readonly SegmentStatus Status = new(
        SegmentSettingsStanding.Unset with { SkipThreshold = 0.85 },
        new SkippableRecordings(40, 38, new SkippableThemes(7, 1), new SkippableThemes(11, 6)),
        new ThemeStanding(LearnedUse.Preparing, 0.6),
        new ThemeStanding(LearnedUse.InUse, 1),
        new SpeechStatus(
            MadeUpSpeechModels.Second,
            [
                new SpeechModelStanding(MadeUpSpeechModels.First, SpeechModelState.InUse),
                new SpeechModelStanding(MadeUpSpeechModels.Second, SpeechModelState.Failed, null, new SpeechModelSetback(SpeechModelFailure.NoSpace, 4096)),
                new SpeechModelStanding(MadeUpSpeechModels.Of("third"), SpeechModelState.Downloading, 100),
            ],
            new HearingCounts(40, 12)));

    [Fact(DisplayName = "BR-CD-029: the recordings a skip is offered in are answered beside those there are, the openings and endings with how many of them a learned model answered")]
    public void EveryCountIsAnsweredUnderItsOwnName()
    {
        SegmentStatusResponder answered = SegmentStatusResponder.Of(Status);

        Assert.Equal(
            new SkippableResponder(
                Recordings: 40,
                Cm: 38,
                Opening: new SkippableThemeResponder(Recordings: 7, ByLearning: 1),
                Ending: new SkippableThemeResponder(Recordings: 11, ByLearning: 6)),
            answered.Skippable);
        Assert.Equal(new SkipThresholdResponder(0.85), answered.SkipThreshold);
    }

    [Fact(DisplayName = "BR-CD-029: the opening and the ending are each answered with whether what was learned is in use and how far it has come")]
    public void EachKindIsAnsweredWithHowFarItHasCome()
        => Assert.Equal(
            new ThemeLearningResponder(new LearnedThemeResponder(LearnedUse.Preparing, 0.6), new LearnedThemeResponder(LearnedUse.InUse, 1)),
            SegmentStatusResponder.Of(Status).Learning);

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: the speech models are answered with the one chosen, how each stands and how large it is, and how many recordings were heard of those that can be")]
    public void TheSpeechModelsAreAnswered()
    {
        SpeechResponder answered = SegmentStatusResponder.Of(Status).Speech;

        Assert.Equal(("second", 40, 12), (answered.Chosen, answered.Recordings, answered.Heard));
        Assert.Equal(
            [
                new SpeechModelResponder("first", MadeUpSpeechModels.First.Bytes, SpeechModelState.InUse, null, null, null),
                new SpeechModelResponder("second", MadeUpSpeechModels.Second.Bytes, SpeechModelState.Failed, null, SpeechModelFailure.NoSpace, 4096),
                new SpeechModelResponder("third", MadeUpSpeechModels.Of("third").Bytes, SpeechModelState.Downloading, 100, null, null),
            ],
            answered.Models);
    }
}

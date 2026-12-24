using Carina.Api.Responder.Segments;
using Carina.Api.Services;
using Carina.Domain.Segments;

namespace Carina.Api.Tests.Unit.App.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentStatusResponderTests
{
    private static readonly SegmentStatus Status = new(
        SegmentSettingsStanding.Unset with { SkipThreshold = 0.85 },
        new SkippableRecordings(40, 38, new SkippableAnime(12, new SkippableThemes(7, 1), new SkippableThemes(11, 6))),
        new ThemeStanding(LearnedUse.Preparing, 0.6),
        new ThemeStanding(LearnedUse.InUse, 1));

    [Fact(DisplayName = "BR-CD-029: the recordings a skip is offered in are answered beside those there are, the openings and endings beside the anime alone, with how many of them a learned model answered")]
    public void EveryCountIsAnsweredUnderItsOwnName()
    {
        SegmentStatusResponder answered = SegmentStatusResponder.Of(Status);

        Assert.Equal(
            new SkippableResponder(
                Recordings: 40,
                Cm: 38,
                Anime: new SkippableAnimeResponder(
                    Recordings: 12,
                    Opening: new SkippableThemeResponder(Recordings: 7, ByLearning: 1),
                    Ending: new SkippableThemeResponder(Recordings: 11, ByLearning: 6))),
            answered.Skippable);
        Assert.Equal(new SkipThresholdResponder(0.85), answered.SkipThreshold);
    }

    [Fact(DisplayName = "BR-CD-029: the opening and the ending are each answered with whether what was learned is in use and how far it has come")]
    public void EachKindIsAnsweredWithHowFarItHasCome()
        => Assert.Equal(
            new ThemeLearningResponder(new LearnedThemeResponder(LearnedUse.Preparing, 0.6), new LearnedThemeResponder(LearnedUse.InUse, 1)),
            SegmentStatusResponder.Of(Status).Learning);
}

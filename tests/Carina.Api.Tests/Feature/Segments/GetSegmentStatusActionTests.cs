using System.Net;
using System.Text.Json;

using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

namespace Carina.Api.Tests.Feature.Segments;

[Trait("Category", "Feature")]
public sealed class GetSegmentStatusActionTests
{
    private static readonly DateTime Taken = new(2026, 11, 7, 18, 6, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "with no recording kept every count is zero, and only the counts, what was learned, the threshold and the speech models are answered")]
    public async Task WithNoRecordingKeptEveryCountIsZero()
    {
        await using SegmentStatusFeature feature = new();

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["skippable", "learning", "skipThreshold", "speech"], Names(data));
        Assert.Equal(
            """{"recordings":0,"cm":0,"opening":{"recordings":0,"byLearning":0},"ending":{"recordings":0,"byLearning":0}}""",
            data.GetProperty("skippable").GetRawText());
    }

    [Fact(DisplayName = "BR-CD-029: the recordings a skip is offered in at the threshold set are answered beside those there are, the openings and endings with how many a learned model answered")]
    public async Task TheRecordingsASkipIsOfferedInAreAnswered()
    {
        await using SegmentStatusFeature feature = new();
        await feature.Settings.SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.6, SegmentStatusFeature.Now), CancellationToken.None);
        feature.Detections.Skippable = new SkippableRecordings(40, 38, new SkippableThemes(7, 0), new SkippableThemes(11, 6));

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            """{"recordings":40,"cm":38,"opening":{"recordings":7,"byLearning":0},"ending":{"recordings":11,"byLearning":6}}""",
            data.GetProperty("skippable").GetRawText());
        Assert.Equal([0.6], feature.Detections.CountedAt);
    }

    [Fact(DisplayName = "BR-CD-029: before any round and without a model in use, the opening and the ending are answered as being prepared, neither of them come any way")]
    public async Task WithNoRoundAndNoModelBothAreBeingPrepared()
    {
        await using SegmentStatusFeature feature = new();

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            """{"opening":{"use":"preparing","progress":0},"ending":{"use":"preparing","progress":0}}""",
            data.GetProperty("learning").GetRawText());
        Assert.Equal(1, feature.Versions.Reads);
    }

    [Fact(DisplayName = "BR-CD-029: with a model in use for the ending alone, the ending is answered as in use and the opening as being prepared, each as far along as the last round that tried it found")]
    public async Task AModelForTheEndingAloneIsInUseForTheEnding()
    {
        await using SegmentStatusFeature feature = new();
        feature.Versions.Keep(2, HandMadeModels.Answering(2, SegmentKind.Ending));
        await TakenAsync(feature, Taken, SegmentTrainingOutcome.Adopted, 2, new LearningFigures(new ThemeFigures(4, 2, 0.9), new ThemeFigures(12, 3, 0.96)));

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((("preparing", 0.4), ("inUse", 1)), Learned(data));
    }

    [Fact(DisplayName = "BR-CS-003, BR-CD-029: with a version without a model in use, the opening and the ending are answered as paused when an earlier version had a model for both")]
    public async Task WithAVersionWithoutAModelWhatWasInUseIsPaused()
    {
        await using SegmentStatusFeature feature = new();
        feature.Versions.Keep(2, HandMadeModels.ForBothThemes);
        (_, JsonElement before) = await feature.DataAsync();
        feature.Versions.Keep(3);

        (_, JsonElement after) = await feature.DataAsync();

        Assert.Equal((("inUse", 0), ("inUse", 0)), Learned(before));
        Assert.Equal((("paused", 0), ("paused", 0)), Learned(after));
    }

    [Fact(DisplayName = "BR-CD-029: after a round that found nothing new, what was learned is still answered as the last round that tried it found it")]
    public async Task WhatWasLearnedIsAsTheLastRoundThatTriedItFoundIt()
    {
        await using SegmentStatusFeature feature = new();
        await TakenAsync(feature, Taken.AddDays(-2), SegmentTrainingOutcome.NotYet, figures: new LearningFigures(new ThemeFigures(1, 1, 0.25), null));
        await TakenAsync(feature, Taken.AddDays(-1), SegmentTrainingOutcome.NotYet, figures: new LearningFigures(new ThemeFigures(7, 3, 0.9), new ThemeFigures(2, 1, 1)));
        await TakenAsync(feature, Taken, SegmentTrainingOutcome.NothingNew);

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((("preparing", 0.7), ("preparing", 0.2)), Learned(data));
    }

    [Fact(DisplayName = "BR-CD-009: the skip threshold is answered as 0.70 while the settings hold none, and as the one they hold once they do")]
    public async Task TheSkipThresholdIsAnswered()
    {
        await using SegmentStatusFeature feature = new();
        (HttpStatusCode status, JsonElement before) = await feature.DataAsync();
        await feature.Settings.SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.6, SegmentStatusFeature.Now), CancellationToken.None);

        (_, JsonElement after) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["current"], Names(before.GetProperty("skipThreshold")));
        Assert.Equal((0.70, 0.6), (before.GetProperty("skipThreshold").GetProperty("current").GetDouble(), after.GetProperty("skipThreshold").GetProperty("current").GetDouble()));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: the speech models are answered with the one chosen, how each stands, what came of one being downloaded, and how many recordings were heard of those that can be")]
    public async Task TheSpeechModelsAreAnswered()
    {
        await using SegmentStatusFeature feature = new();
        await feature.Settings.SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.7, null, new SpeechModelId("second")), CancellationToken.None);
        feature.Standings.Standings =
        [
            new SpeechModelStanding(MadeUpSpeechModels.First, SpeechModelState.InUse),
            new SpeechModelStanding(MadeUpSpeechModels.Second, SpeechModelState.Downloading, 100),
        ];
        feature.Hearings.Counts = new HearingCounts(40, 12);

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            $$"""{"chosen":"second","models":[{"id":"first","bytes":{{MadeUpSpeechModels.First.Bytes}},"state":"inUse","received":null,"failure":null,"short":null},{"id":"second","bytes":{{MadeUpSpeechModels.Second.Bytes}},"state":"downloading","received":100,"failure":null,"short":null}],"recordings":40,"heard":12}""",
            data.GetProperty("speech").GetRawText());
    }

    [Theory(DisplayName = "BR-CD-032, BR-CD-039: while no model is in use, the one chosen is answered with why it could not be downloaded, and the recordings are counted with it")]
    [InlineData(SpeechModelFailure.NoSpace, 4096L, """ "failure":"noSpace","short":4096 """)]
    [InlineData(SpeechModelFailure.Unreachable, null, """ "failure":"unreachable","short":null """)]
    [InlineData(SpeechModelFailure.NotWritable, null, """ "failure":"notWritable","short":null """)]
    [InlineData(SpeechModelFailure.Damaged, null, """ "failure":"damaged","short":null """)]
    public async Task WhileNoModelIsInUseTheFailureIsAnswered(SpeechModelFailure failure, long? lacking, string answered)
    {
        await using SegmentStatusFeature feature = new();
        feature.Standings.InUse = null;
        feature.Standings.Standings =
        [
            new SpeechModelStanding(MadeUpSpeechModels.First, SpeechModelState.Failed, null, new SpeechModelSetback(failure, lacking)),
            new SpeechModelStanding(MadeUpSpeechModels.Second, SpeechModelState.Missing),
        ];

        (HttpStatusCode status, JsonElement data) = await feature.DataAsync();
        JsonElement models = data.GetProperty("speech").GetProperty("models");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains($""" "state":"failed","received":null,{answered.Trim()} """.Trim(), models[0].GetRawText(), StringComparison.Ordinal);
        Assert.Equal("missing", models[1].GetProperty("state").GetString());
        Assert.Equal(["first"], feature.Hearings.CountedWith);
    }

    [Theory(DisplayName = "BR-CD-039: every state a speech model can stand in is answered by its name")]
    [InlineData(SpeechModelState.Missing, "missing")]
    [InlineData(SpeechModelState.Waiting, "waiting")]
    [InlineData(SpeechModelState.Downloading, "downloading")]
    [InlineData(SpeechModelState.Failed, "failed")]
    [InlineData(SpeechModelState.Checking, "checking")]
    [InlineData(SpeechModelState.Ready, "ready")]
    [InlineData(SpeechModelState.InUse, "inUse")]
    public async Task EveryStateIsAnsweredByItsName(SpeechModelState state, string answered)
    {
        await using SegmentStatusFeature feature = new();
        feature.Standings.Standings = [new SpeechModelStanding(MadeUpSpeechModels.First, state)];

        (_, JsonElement data) = await feature.DataAsync();

        Assert.Equal(answered, data.GetProperty("speech").GetProperty("models")[0].GetProperty("state").GetString());
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: a machine that can run no speech model is answered an empty list, and no recording is counted")]
    public async Task AMachineThatCanRunNoneIsAnsweredAnEmptyList()
    {
        await using SegmentStatusFeature feature = new();
        feature.Standings.InUse = null;

        (_, JsonElement data) = await feature.DataAsync();

        Assert.Equal("""{"chosen":"first","models":[],"recordings":0,"heard":0}""", data.GetProperty("speech").GetRawText());
        Assert.Empty(feature.Hearings.CountedWith);
    }

    [Fact(DisplayName = "a caller who has not signed in cannot read the status, and nothing is counted for them")]
    public async Task ACallerWhoHasNotSignedInCannotReadTheStatus()
    {
        await using var feature = new SegmentStatusFeature();
        using HttpClient anonymous = feature.Anonymous();

        using HttpResponseMessage response = await anonymous.GetAsync(new Uri(SegmentStatusFeature.Path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Empty(feature.Detections.CountedAt);
        Assert.Empty(feature.Hearings.CountedWith);
        Assert.Equal(0, feature.Versions.Reads);
        Assert.Equal(0, feature.Settings.Reads);
    }

    [Fact(DisplayName = "BR-CD-029: once the day's round put what it learned in use, the kind it was right about often enough is answered as in use and the other as being prepared, each as far along as it found")]
    public async Task WhatTheDaysRoundPutInUseIsInUseForItsKind()
    {
        await using SegmentTrainingFeature feature = new();
        feature.Trainer.Questions =
        [
            .. WeeklyEpisodes.Asking(SegmentKind.Opening, 4, "架空の物語", "べつの航海"),
            .. WeeklyEpisodes.Asking(SegmentKind.Ending, 4, "架空の物語", "べつの航海", "さらに別の庭"),
        ];

        SegmentTrainingLook look = await feature.RoundAsync();
        (HttpStatusCode status, JsonElement data) = await feature.StatusAsync();

        Assert.Equal((SegmentTrainingOutcome.Adopted, (int?)2), (look.Round?.Outcome, look.Round?.Version));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((("preparing", 2.0 / 3), ("inUse", 1)), Learned(data));
    }

    [Fact(DisplayName = "BR-CD-029: while what the day's round learned is right in too few places it is answered as being prepared, and the version in use stays")]
    public async Task WhatTheDaysRoundWasRightAboutTooSeldomIsBeingPrepared()
    {
        await using SegmentTrainingFeature feature = new();
        feature.Trainer.Questions = WeeklyEpisodes.Asking(SegmentKind.Opening, 6, "架空の物語", "べつの航海");

        SegmentTrainingLook look = await feature.RoundAsync();
        (_, JsonElement data) = await feature.StatusAsync();

        Assert.Equal((SegmentTrainingOutcome.NotYet, null), (look.Round?.Outcome, look.Round?.Version));
        Assert.Equal((("preparing", 2.0 / 3), ("preparing", 0)), Learned(data));
        Assert.Single(feature.Rounds.Taken);
        Assert.Single(feature.Versions.Kept);
    }

    [Fact(DisplayName = "BR-CD-029: when what the day's round learned is right in too few places the model in use is let go: the kinds it was in use for are answered as paused from then on")]
    public async Task AModelTheDaysRoundLetGoIsPaused()
    {
        await using SegmentTrainingFeature feature = new();
        feature.Versions.Keep(2, HandMadeModels.ForBothThemes);
        feature.Trainer.Questions = WeeklyEpisodes.Asking(SegmentKind.Opening, 4, "架空の物語", "べつの航海");
        (_, JsonElement before) = await feature.StatusAsync();

        SegmentTrainingLook look = await feature.RoundAsync();
        (_, JsonElement after) = await feature.StatusAsync();

        Assert.Equal((SegmentTrainingOutcome.WentBack, (int?)3), (look.Round?.Outcome, look.Round?.Version));
        Assert.Equal((("inUse", 0), ("inUse", 0)), Learned(before));
        Assert.Equal((("paused", 2.0 / 3), ("paused", 0)), Learned(after));
    }

    private static string[] Names(JsonElement shape) => [.. shape.EnumerateObject().Select(field => field.Name)];

    private static ((string? Use, double Progress) Opening, (string? Use, double Progress) Ending) Learned(JsonElement data)
    {
        JsonElement learning = data.GetProperty("learning");

        return (Of(learning.GetProperty("opening")), Of(learning.GetProperty("ending")));

        static (string? Use, double Progress) Of(JsonElement theme) => (theme.GetProperty("use").GetString(), theme.GetProperty("progress").GetDouble());
    }

    private static async Task TakenAsync(
        SegmentStatusFeature feature,
        DateTime at,
        SegmentTrainingOutcome outcome,
        int? made = null,
        LearningFigures? figures = null)
        => await feature.Rounds.TakeAsync(SegmentLearningRound.Rehydrate(SegmentLearningRound.DayOf(at), at, outcome, made, figures), CancellationToken.None);
}

using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Api.Tests.Unit.App.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentStatusServiceTests
{
    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Taken = new(2026, 11, 7, 18, 6, 0, DateTimeKind.Utc);

    private static readonly LearningFigures Figures = new(new ThemeFigures(7, 3, 0.9), new ThemeFigures(2, 1, 1));

    private readonly HeldRecordingDetections detections = new();

    private readonly HeldSegmentModelVersions versions = new();

    private readonly HeldSegmentSettings settings = new();

    private readonly HeldSegmentLearningRounds rounds = new();

    private readonly HeldSpeechModelStandings standings = new() { Standings = [new SpeechModelStanding(MadeUpSpeechModels.First, SpeechModelState.InUse)] };

    private readonly HeldHearingCounter hearings = new() { Counts = new HearingCounts(40, 12) };

    [Theory(DisplayName = "BR-CD-029: the recordings a skip is offered in are counted at the threshold in force, 0.70 while the settings hold none")]
    [InlineData(null, SegmentSettingsStanding.DefaultSkipThreshold)]
    [InlineData(0.6, 0.6)]
    public async Task TheRecordingsAreCountedAtTheThresholdInForce(double? held, double inForce)
    {
        SkippableRecordings counted = new(40, 38, new SkippableThemes(7, 0), new SkippableThemes(11, 7));
        detections.Skippable = counted;

        if (held is double threshold)
        {
            await settings.SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, threshold, Now), CancellationToken.None);
        }

        SegmentStatus status = await ReadAsync();

        Assert.Equal((counted, inForce), (status.Skippable, status.Settings.SkipThreshold));
        Assert.Equal([inForce], detections.CountedAt);
    }

    [Fact(DisplayName = "BR-CD-029: a kind the model in use answers for is in use, one only an earlier model answered for is paused, and one no model answered for is being prepared")]
    public async Task EachKindStandsAsTheModelsKeptAnswerForIt()
    {
        List<(LearnedUse Opening, LearnedUse Ending)> stood = [await UsesAsync()];

        versions.Keep(2, HandMadeModels.Answering(2, SegmentKind.Ending));
        stood.Add(await UsesAsync());
        versions.Keep(3, HandMadeModels.ForBothThemes);
        stood.Add(await UsesAsync());
        versions.Keep(4, HandMadeModels.Answering(2, SegmentKind.Opening));
        stood.Add(await UsesAsync());
        versions.Keep(5);
        stood.Add(await UsesAsync());

        Assert.Equal(
            [
                (LearnedUse.Preparing, LearnedUse.Preparing),
                (LearnedUse.Preparing, LearnedUse.InUse),
                (LearnedUse.InUse, LearnedUse.InUse),
                (LearnedUse.InUse, LearnedUse.Paused),
                (LearnedUse.Paused, LearnedUse.Paused),
            ],
            stood);
    }

    [Fact(DisplayName = "BR-CD-029: each kind has come as far as the latest round that tried it found, also when later rounds had nothing to try")]
    public async Task WhatAnOlderRoundFoundStaysWhenLaterRoundsTriedNothing()
    {
        await TakeAsync(Taken, SegmentTrainingOutcome.NotYet, Figures);
        await TakeAsync(Taken.AddDays(1), SegmentTrainingOutcome.NothingNew);
        await TakeAsync(Taken.AddDays(2), SegmentTrainingOutcome.NothingToLearnFrom);
        await TakeAsync(Taken.AddDays(3), SegmentTrainingOutcome.Failed);

        SegmentStatus status = await ReadAsync();

        Assert.Equal((0.7, 0.2), Come(status));
    }

    [Fact(DisplayName = "BR-CD-029: of two rounds that tried what they learned, each kind has come as far as the later one found, whatever version is in use")]
    public async Task EachKindHasComeAsFarAsTheLaterOfTwoRoundsFound()
    {
        LearningFigures earlier = new(new ThemeFigures(12, 3, 0.96), null);
        versions.Keep(2, HandMadeModels.Answering(2, SegmentKind.Opening));
        await TakeAsync(Taken, SegmentTrainingOutcome.Adopted, earlier, 2);
        await TakeAsync(Taken.AddDays(1), SegmentTrainingOutcome.WentBack, Figures, 3);

        SegmentStatus status = await ReadAsync();

        Assert.Equal((0.7, 0.2), Come(status));
    }

    [Fact(DisplayName = "BR-CD-029: neither kind has come any way when no round tried what it learned")]
    public async Task NeitherKindHasComeAnyWayWhenNoRoundTriedAnything()
    {
        await TakeAsync(Taken, SegmentTrainingOutcome.NothingToLearnFrom);

        SegmentStatus status = await ReadAsync();

        Assert.Equal((0, 0), Come(status));
    }

    [Fact(DisplayName = "BR-CD-029: neither kind has come any way before any round was taken")]
    public async Task NeitherKindHasComeAnyWayBeforeAnyRound()
    {
        SegmentStatus status = await ReadAsync();

        Assert.Equal((0, 0), Come(status));
    }

    [Theory(DisplayName = "BR-CD-032, BR-CD-039: the recordings heard are counted with the model in use, and with the one chosen while none is in use")]
    [InlineData(null, "first", "first", "first")]
    [InlineData("second", "first", "second", "first")]
    [InlineData("second", null, "second", "second")]
    [InlineData("a model of a later version", null, "first", "first")]
    public async Task TheRecordingsHeardAreCountedWithTheModelInUse(string? held, string? inUse, string chosen, string counted)
    {
        standings.InUse = inUse is null ? null : new SpeechModelInUse(MadeUpSpeechModels.First, inUse == chosen);

        if (held is not null)
        {
            await settings.SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.7, null, new SpeechModelId(held)), CancellationToken.None);
        }

        SpeechStatus speech = (await ReadAsync()).Speech;

        Assert.Equal((chosen, new HearingCounts(40, 12)), (speech.Chosen.Id.Value, speech.Counts));
        Assert.Same(standings.Standings, speech.Models);
        Assert.Equal([counted], hearings.CountedWith);
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: with no speech model this machine can run no recording is counted, and the standard model stands as the one chosen")]
    public async Task WithNoSpeechModelNothingIsCounted()
    {
        standings.Standings = [];
        standings.InUse = null;

        SpeechStatus speech = (await ReadAsync()).Speech;

        Assert.Equal(("first", HearingCounts.None), (speech.Chosen.Id.Value, speech.Counts));
        Assert.Empty(speech.Models);
        Assert.Empty(hearings.CountedWith);
    }

    private static (double Opening, double Ending) Come(SegmentStatus status) => (status.Opening.Progress, status.Ending.Progress);

    private async Task<(LearnedUse Opening, LearnedUse Ending)> UsesAsync()
    {
        SegmentStatus status = await ReadAsync();

        return (status.Opening.Use, status.Ending.Use);
    }

    private async Task TakeAsync(DateTime at, SegmentTrainingOutcome outcome, LearningFigures? figures = null, int? made = null)
        => await rounds.TakeAsync(SegmentLearningRound.Rehydrate(SegmentLearningRound.DayOf(at), at, outcome, made, figures), CancellationToken.None);

    private async Task<SegmentStatus> ReadAsync()
    {
        ServiceResult<SegmentStatus> result = await new SegmentStatusService(detections, versions, settings, rounds, MadeUpSpeechModels.Both(), standings, hearings).ReadAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);

        return result.Data!;
    }
}

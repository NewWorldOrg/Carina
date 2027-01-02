using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Api.Tests.DbIntegration.App.Segments;

[Collection(AppDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SegmentStatusServiceTests(AppDatabase database) : IAsyncLifetime
{
    private const string Screens = "https://screens.example";

    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Taken = new(2026, 11, 7, 18, 6, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly RaisedApplication application = database.Application(
        new HandTurnedClock(new DateTimeOffset(Now)),
        Screens,
        services => services.AddSingleton(MadeUpSpeechModels.Both()));

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

        await context.Set<SegmentLearningRound>().ExecuteDeleteAsync(Cancel);
        await context.Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await context.Set<SegmentSettings>().ExecuteDeleteAsync(Cancel);
        await context.Set<SegmentModelVersion>().Where(version => version.Number > SegmentModelVersion.FirstNumber).ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await application.DisposeAsync();

    [Fact(DisplayName = "BR-CS-003, BR-CD-029: on the tables as the migrations leave them the status holds no recording a skip is offered in, an opening and an ending still being prepared that have come no way, and the threshold no one set")]
    public async Task OnTheTablesAsTheMigrationsLeaveThemNothingIsInUse()
    {
        SegmentStatus status = await ReadAsync();

        ThemeStanding untried = new(LearnedUse.Preparing, 0);

        Assert.Equal((0, new SkippableThemes(0, 0), new SkippableThemes(0, 0)), (status.Skippable.Breaks, status.Skippable.Openings, status.Skippable.Endings));
        Assert.Equal((untried, untried), (status.Opening, status.Ending));
        Assert.Equal(SegmentSettingsStanding.Unset, status.Settings);
        Assert.Equal(("first", HearingCounts.None), (status.Speech.Chosen.Id.Value, status.Speech.Counts));
        Assert.Equal([SpeechModelState.Missing, SpeechModelState.Missing], status.Speech.Models.Select(model => model.State));
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: the speech model the tables name as chosen is read into the status, and one this version does not know is the standard one")]
    public async Task TheSpeechModelChosenIsReadIntoTheStatus()
    {
        await ChooseAsync("second");
        Assert.Equal("second", (await ReadAsync()).Speech.Chosen.Id.Value);

        await ChooseAsync("a model of a later version");
        Assert.Equal("first", (await ReadAsync()).Speech.Chosen.Id.Value);
    }

    [Fact(DisplayName = "BR-CD-029: what the tables hold is read into the status: the recordings a skip of the opening or the ending is offered in at the threshold set, whether each kind is in use or was before, how far the last round that tried it found it to have come, and the threshold set")]
    public async Task WhatTheTablesHoldIsReadIntoTheStatus()
    {
        LearningFigures figures = new(new ThemeFigures(4, 2, 0.9), new ThemeFigures(12, 3, 0.96));
        await using (AsyncServiceScope scope = application.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            ISegmentLearningRoundRepository rounds = services.GetRequiredService<ISegmentLearningRoundRepository>();

            await services.GetRequiredService<ISegmentModelVersionRepository>().AddAsync(HandMadeModels.Answering(2, SegmentKind.Opening), Taken.AddDays(-2), Cancel);
            await services.GetRequiredService<ISegmentModelVersionRepository>().AddAsync(HandMadeModels.Answering(2, SegmentKind.Ending), Taken, Cancel);
            await rounds.TakeAsync(Round(Taken.AddDays(-2), SegmentTrainingOutcome.NotYet, figures: new LearningFigures(new ThemeFigures(1, 1, 0.25), null)), Cancel);
            await rounds.TakeAsync(Round(Taken.AddDays(-1), SegmentTrainingOutcome.Adopted, 3, figures), Cancel);
            await rounds.TakeAsync(Round(Taken, SegmentTrainingOutcome.NothingNew), Cancel);
            await services.GetRequiredService<ISegmentSettingsRepository>().SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.85, Taken), Cancel);
            await DetectedAsync(services, 1, 0.83);
            await DetectedAsync(services, 1, 0.9);
            await DetectedAsync(services, 1, 1);
        }

        SegmentStatus status = await ReadAsync();

        Assert.Equal((new SkippableThemes(3, 0), new SkippableThemes(2, 1)), (status.Skippable.Openings, status.Skippable.Endings));
        Assert.Equal(
            (new ThemeStanding(LearnedUse.Paused, 0.4), new ThemeStanding(LearnedUse.InUse, 1)),
            (status.Opening, status.Ending));
        Assert.Equal(new SegmentSettingsStanding { SkipThreshold = 0.85, SkipThresholdChangedAt = Taken }, status.Settings);
    }

    private async Task ChooseAsync(string model)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<ISegmentSettingsRepository>().SaveAsync(
            SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, SegmentSettingsStanding.DefaultSkipThreshold, null, new SpeechModelId(model)),
            Cancel);
    }

    private static SegmentLearningRound Round(DateTime at, SegmentTrainingOutcome outcome, int? made = null, LearningFigures? figures = null)
        => SegmentLearningRound.Rehydrate(SegmentLearningRound.DayOf(at), at, outcome, made, figures);

    private static async Task DetectedAsync(IServiceProvider services, double opening, double ending)
    {
        Recording recording = RecordingFeature.Begin(RecordingId.New(), name: "架空の物語", genres: [new ProgrammeGenre(7, 0)]);
        SegmentSpan[] segments =
        [
            new(TimeSpan.Zero, TimeSpan.FromSeconds(90), SegmentKind.Opening, opening),
            new(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(1650), SegmentKind.Programme, null),
            new(TimeSpan.FromSeconds(1650), TimeSpan.FromSeconds(1740), SegmentKind.Ending, ending),
            new(TimeSpan.FromSeconds(1740), TimeSpan.FromSeconds(1800), SegmentKind.Programme, null),
        ];

        await services.GetRequiredService<IRecordingRepository>().AddAsync(recording, Cancel);
        await services.GetRequiredService<IRecordingDetectionRepository>().KeepAsync(
            RecordingDetection.Of(recording.Id, SegmentModelVersion.FirstNumber, SegmentDetection.Judged(segments, TimeSpan.FromMinutes(30), []), 2, Taken, Taken),
            Cancel);
    }

    private async Task<SegmentStatus> ReadAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        ServiceResult<SegmentStatus> read = await scope.ServiceProvider.GetRequiredService<SegmentStatusService>().ReadAsync(Cancel);

        return read.Data!;
    }
}

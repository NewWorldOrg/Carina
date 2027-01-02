using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Unit.Infra.Segments;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Segments;

[Trait("Category", "DbIntegration")]
public sealed class WordsHearingJobTests : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly WordsHearingHarness made = new();

    private readonly HandTurnedClock clock = new(new DateTimeOffset(SegmentDetectionHarness.Now).AddTicks(7));

    private readonly MigratedRepositoryDatabase database;

    private readonly ServiceProvider container;

    public WordsHearingJobTests(MigratedRepositoryDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        this.database = database;
        container = Raised(services =>
        {
            services.AddSingleton(made.Settings);
            services.AddSingleton(made.Models);
            services.AddSingleton<ISpeechModelStandings>(made.Standings);
        });
    }

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await context.Set<RecordingHearing>().ExecuteDeleteAsync(Cancel);
        await context.Set<LearningExtraction>().ExecuteDeleteAsync(Cancel);
        await context.Set<Recording>().ExecuteDeleteAsync(Cancel);
        await context.Set<SegmentSettings>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync()
    {
        await container.DisposeAsync();
        made.Dispose();
    }

    [Fact(DisplayName = "BR-CD-032: detected, heard, detected again with the words, looked at with nothing new to hear, and quiet from then on")]
    public async Task HearingAndDetectingFallQuiet()
    {
        RecordingId id = await KeptAsync();

        Assert.Equal((id, null), (await DetectAsync(), await DetectAsync()));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 2, true), await HearAsync());
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync());

        DateTime words = (await HearingAsync(id)).WordsAt!.Value;

        Assert.Equal((id, null), (await DetectAsync(), await DetectAsync()));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await HearAsync());

        RecordingHearing followed = await HearingAsync(id);

        Assert.True(followed.WordsAt <= words && followed.FinishedAt > words);
        Assert.Null(await DetectAsync());
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync());
        Assert.Null(await DetectAsync());
        Assert.Equal(2, made.Listener.Asked.Count);
    }

    [Fact(DisplayName = "BR-CD-032: a place that failed is tried once more after the app starts again, and then the recording is detected with its words too")]
    public async Task AFailedPlaceIsTriedAfterTheAppStartsAgain()
    {
        RecordingId id = await KeptAsync();
        made.Listener.Answer = (asked, _) => Task.FromResult(asked.From < TimeSpan.FromSeconds(120) ? WordsListened.Failed("whisper exited 3") : WordsListened.Heard("架空の声"));
        await DetectAsync();

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 1, true), await HearAsync());
        Assert.Equal(id, await DetectAsync());
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await HearAsync());
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync());
        Assert.Equal((2, 1), (made.Listener.Asked.Count, (await HearingAsync(id)).FailedPlaces));

        made.Listener.Answer = (_, _) => Task.FromResult(WordsListened.Heard("架空の声"));
        WordsHearingJob again = ActivatorUtilities.CreateInstance<WordsHearingJob>(container);

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 1, true), await HearAsync(again));
        Assert.Equal((3, 0), (made.Listener.Asked.Count, (await HearingAsync(id)).FailedPlaces));
        Assert.Equal(id, await DetectAsync());
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await HearAsync(again));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync(again));
        Assert.Null(await DetectAsync());
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-039: choosing another model and then the first again, the app starting again in the middle of the download and before the way back, hears the recording once with each, detects it once more each time, and falls quiet")]
    public async Task ChoosingAnotherModelAndTheFirstAgainFallsQuiet()
    {
        RecordingId id = await KeptAsync();
        await using ModelServer server = new();
        using TempTree folder = new();
        SpeechModels models = MadeUpSpeechModels.Both(server.Address);

        await using (ServiceProvider first = WithModels(models, folder))
        {
            await DetectAsync(first);
            Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync(first));

            await first.GetRequiredService<SpeechModelJob>().LookAsync(Cancel);
            await HeardAndQuietAsync(first, id, heard: 2, asked: 2, model: "first");

            await ChooseAsync(first, "second");
            await StopPartWayAsync(first, server);
        }

        await using (ServiceProvider second = WithModels(models, folder))
        {
            Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync(second));

            await second.GetRequiredService<SpeechModelJob>().LookAsync(Cancel);
            await HeardAndQuietAsync(second, id, heard: 2, asked: 4, model: "second");

            await ChooseAsync(second, "first");
        }

        await using ServiceProvider third = WithModels(models, folder);
        await third.GetRequiredService<SpeechModelJob>().LookAsync(Cancel);
        await HeardAndQuietAsync(third, id, heard: 0, asked: 4, model: "first");
    }

    [Fact(DisplayName = "BR-CD-039: deleting the model that is not in use leaves what was heard as it is: nothing is heard or detected again")]
    public async Task DeletingAModelThatIsNotInUseChangesNothingHeard()
    {
        RecordingId id = await KeptAsync();
        using TempTree folder = new();
        SpeechModels models = MadeUpSpeechModels.Both();

        foreach (SpeechModelFile file in models.Offered.SelectMany(model => model.Files))
        {
            folder.Holding(file.Name, MadeUpSpeechModels.Content(file.Name));
        }

        await using ServiceProvider app = WithModels(models, folder);
        SpeechModelBoard board = app.GetRequiredService<SpeechModelBoard>();
        await app.GetRequiredService<SpeechModelJob>().LookAsync(Cancel);
        await DetectAsync(app);
        await HeardAndQuietAsync(app, id, heard: 2, asked: 2, model: "first");

        Assert.Null(board.Delete(models.Offered[1], models.Offered[0]));

        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync(app));
        Assert.Null(await DetectAsync(app));
        Assert.Equal((SpeechModelState.InUse, SpeechModelState.Missing, 2), (board.Of(models.Offered[0]).State, board.Of(models.Offered[1]).State, made.Listener.Asked.Count));
    }

    private async Task HeardAndQuietAsync(ServiceProvider app, RecordingId id, int heard, int asked, string model)
    {
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, heard, true), await HearAsync(app));
        Assert.Equal((id, null), (await DetectAsync(app), await DetectAsync(app)));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare, id, 0, true), await HearAsync(app));
        Assert.Null(await DetectAsync(app));
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync(app));
        Assert.Equal((asked, $"{model}+1"), (made.Listener.Asked.Count, (await HearingAsync(id)).Model));
    }

    private async Task StopPartWayAsync(ServiceProvider app, ModelServer server)
    {
        using CancellationTokenSource stopping = new();
        server.Answer = async (asked, to, cancel) =>
        {
            await ModelServer.FirstBytesAsync(asked, to, 100, cancel);
            await Task.Delay(Timeout.Infinite, cancel);
        };

        Task<bool> looking = app.GetRequiredService<SpeechModelJob>().LookAsync(stopping.Token);
        await Eventually.Happens(() => app.GetRequiredService<ISpeechModelStandings>().Read().Any(standing => standing.Received is 100), "the download has begun");
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await app.GetRequiredService<WordsHearingJob>().LookAsync(Cancel));
        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => looking);
        server.Answer = ModelServer.WholeAsync;
    }

    private static async Task ChooseAsync(ServiceProvider app, string model)
    {
        await using AsyncServiceScope scope = app.CreateAsyncScope();
        ISegmentSettingsRepository settings = scope.ServiceProvider.GetRequiredService<ISegmentSettingsRepository>();

        await settings.SaveAsync(SegmentSettingsStanding.Over(await settings.ReadAsync(Cancel)).Choose(new SpeechModelId(model), app.GetRequiredService<SpeechModels>())!, Cancel);
    }

    private ServiceProvider WithModels(SpeechModels models, TempTree folder)
        => Raised(services =>
        {
            services.AddSingleton(made.Settings with { Models = folder.Root });
            services.AddSingleton(models);
        });

    private ServiceProvider Raised(Action<IServiceCollection> also)
        => database.Infrastructure(services =>
        {
            services.AddSingleton<IBusynessReader>(new HeldBusyness(() => new Busyness(false, false, null)));
            services.AddSingleton<IWordsListener>(made.Listener);
            services.AddSingleton(made.Mounts);
            services.AddSingleton<TimeProvider>(clock);
            also(services);
        });

    private async Task<RecordingId> KeptAsync()
    {
        RecordingId id = await made.DetectedAsync(0);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;

        await services.GetRequiredService<IRecordingRepository>().AddAsync(made.Detection.Hearings.Recordings[0], Cancel);
        await services.GetRequiredService<ILearningExtractionRepository>().AddAsync(made.Detection.Records.Row(id)!, Cancel);

        foreach (LearningDataBlock block in made.Detection.Data.Of(id))
        {
            await services.GetRequiredService<ILearningDataRepository>().KeepAsync(block, Cancel);
        }

        return id;
    }

    private async Task<RecordingId?> DetectAsync(ServiceProvider? app = null)
    {
        clock.Turn(TimeSpan.FromMinutes(1));

        return (await (app ?? container).GetRequiredService<SegmentDetectionJob>().LookAsync(Cancel)).Detected?.RecordingId;
    }

    private Task<WordsHearingLook> HearAsync(WordsHearingJob? job = null)
    {
        clock.Turn(TimeSpan.FromMinutes(1));

        return (job ?? container.GetRequiredService<WordsHearingJob>()).LookAsync(Cancel);
    }

    private Task<WordsHearingLook> HearAsync(ServiceProvider app) => HearAsync(app.GetRequiredService<WordsHearingJob>());

    private async Task<RecordingHearing> HearingAsync(RecordingId id)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>().FindHearingAsync(id, Cancel))!;
    }
}

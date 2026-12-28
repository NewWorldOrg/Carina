using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Segments;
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

    private readonly ServiceProvider container;

    public WordsHearingJobTests(MigratedRepositoryDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        container = database.Infrastructure(services =>
        {
            services.AddSingleton<IBusynessReader>(new HeldBusyness(() => new Busyness(false, false, null)));
            services.AddSingleton<IWordsListener>(made.Listener);
            services.AddSingleton(made.Settings);
            services.AddSingleton(made.Mounts);
            services.AddSingleton<TimeProvider>(clock);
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

    private async Task<RecordingId?> DetectAsync()
    {
        clock.Turn(TimeSpan.FromMinutes(1));

        return (await container.GetRequiredService<SegmentDetectionJob>().LookAsync(Cancel)).Detected?.RecordingId;
    }

    private Task<WordsHearingLook> HearAsync(WordsHearingJob? job = null)
    {
        clock.Turn(TimeSpan.FromMinutes(1));

        return (job ?? container.GetRequiredService<WordsHearingJob>()).LookAsync(Cancel);
    }

    private async Task<RecordingHearing> HearingAsync(RecordingId id)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<IHeardWordsRepository>().FindHearingAsync(id, Cancel))!;
    }
}

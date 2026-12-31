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
public sealed class SponsorLettersJobTests : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly SponsorLettersHarness made = new();

    private readonly HandTurnedClock clock = new(new DateTimeOffset(SegmentDetectionHarness.Now).AddTicks(7));

    private readonly ServiceProvider container;

    public SponsorLettersJobTests(MigratedRepositoryDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        container = database.Infrastructure(services =>
        {
            services.AddSingleton<IBusynessReader>(new HeldBusyness(() => new Busyness(false, false, null)));
            services.AddSingleton<ISponsorLettersReader>(made.Reader);
            services.AddSingleton<IWordsListener>(made.Made.Listener);
            services.AddSingleton(made.Settings);
            services.AddSingleton(made.Made.Settings);
            services.AddSingleton(made.Made.Models);
            services.AddSingleton<ISpeechModelStandings>(made.Made.Standings);
            services.AddSingleton(made.Made.Mounts);
            services.AddSingleton<TimeProvider>(clock);
        });
    }

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext context = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<RecordingDetection>().ExecuteDeleteAsync(Cancel);
        await context.Set<RecordingHearing>().ExecuteDeleteAsync(Cancel);
        await context.Set<RecordingSighting>().ExecuteDeleteAsync(Cancel);
        await context.Set<LearningExtraction>().ExecuteDeleteAsync(Cancel);
        await context.Set<Recording>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync()
    {
        await container.DisposeAsync();
        made.Dispose();
    }

    [Fact(DisplayName = "BR-CD-037: detected, looked at, detected again with the letters, followed by a look with nothing new to read, and quiet from then on")]
    public async Task LookingAndDetectingFallQuiet()
    {
        RecordingId id = await KeptAsync();

        Assert.Equal((id, null), (await DetectAsync(), await DetectAsync()));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 2, true), await LookAsync());
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await LookAsync());
        Assert.Equal((id, null), (await DetectAsync(), await DetectAsync()));
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare, id, 0, true), await LookAsync());
        Assert.Null(await DetectAsync());
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await LookAsync());
        Assert.Equal(2, made.Reader.Asked.Count);
    }

    [Fact(DisplayName = "BR-CD-032, BR-CD-037: a recording heard and looked at in turn, each after the other's detection, falls quiet too, with every place heard and looked at once")]
    public async Task HearingAndLookingFallQuietTogether()
    {
        RecordingId id = await KeptAsync();
        int detected = 0;

        for (int round = 0; round < 6; round++)
        {
            detected += await DetectAsync() is null ? 0 : 1;
            await HearAsync();
            detected += await DetectAsync() is null ? 0 : 1;
            await LookAsync();
        }

        Assert.Equal(3, detected);
        Assert.Null(await DetectAsync());
        Assert.Equal(new SponsorLettersLook(SpareTimeVerdict.Spare), await LookAsync());
        Assert.Equal(new WordsHearingLook(SpareTimeVerdict.Spare), await HearAsync());
        Assert.Equal(2, made.Reader.Asked.Count);
        Assert.Equal(made.Made.Heard.Distinct(), made.Made.Heard);
        Assert.NotNull(made.Detection.Records.Row(id));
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

    private Task<WordsHearingLook> HearAsync()
    {
        clock.Turn(TimeSpan.FromMinutes(1));

        return container.GetRequiredService<WordsHearingJob>().LookAsync(Cancel);
    }

    private Task<SponsorLettersLook> LookAsync()
    {
        clock.Turn(TimeSpan.FromMinutes(1));

        return container.GetRequiredService<SponsorLettersJob>().LookAsync(Cancel);
    }
}

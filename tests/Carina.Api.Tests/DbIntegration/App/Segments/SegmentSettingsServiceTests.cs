using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Api.Tests.DbIntegration.App.Segments;

[Collection(AppDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SegmentSettingsServiceTests : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly SpeechModelsOnDisk files = new();

    private readonly RaisedApplication application;

    public SegmentSettingsServiceTests(AppDatabase database)
        => application = database.Application(
            new HandTurnedClock(),
            "https://screens.example",
            services =>
            {
                services.AddSingleton(new SpeechModels([MadeUpSpeechModels.First, MadeUpSpeechModels.Second]));
                services.AddSingleton(files.Settings);
            });

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<SegmentSettings>().ExecuteDeleteAsync(Cancel);
        files.Hold(application.Services, MadeUpSpeechModels.First, MadeUpSpeechModels.Second);
    }

    public async Task DisposeAsync()
    {
        await application.DisposeAsync();
        files.Dispose();
    }

    [Fact(DisplayName = "BR-CD-039: whoever waits for a speech model to be chosen is told once the choice can be read, and is not told when the same one is chosen once more")]
    public async Task WhoeverWaitsIsToldOnceTheChoiceCanBeRead()
    {
        Task<string?> seen = WaitAndReadAsync();
        ServiceResult<SegmentSettingsInForce> changed = await ChangeAsync(null, "second");

        Assert.Equal("second", changed.Data!.SpeechModel.Id.Value);
        Assert.Equal("second", await seen.WaitAsync(Eventually.Patience));

        await ChangeAsync(null, "second");

        Assert.False(application.Services.GetRequiredService<ChosenAtOnce>().TryTake());
    }

    [Fact(DisplayName = "BR-CD-039: the threshold and the speech model chosen together are kept in one row, each staying when only the other moves")]
    public async Task BothAreKeptInOneRow()
    {
        await ChangeAsync(0.8, "second");
        await ChangeAsync(0.9, null);

        Assert.Equal((0.9, "second"), await KeptAsync());

        await ChangeAsync(null, "first");

        Assert.Equal((0.9, "first"), await KeptAsync());
    }

    private async Task<string?> WaitAndReadAsync()
    {
        ChosenAtOnce told = application.Services.GetRequiredService<ChosenAtOnce>();

        await told.WaitAsync(Cancel);
        Assert.True(told.TryTake());

        return (await KeptAsync()).Model;
    }

    private async Task<(double Threshold, string? Model)> KeptAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();
        SegmentSettingsStanding kept = SegmentSettingsStanding.Over(await scope.ServiceProvider.GetRequiredService<ISegmentSettingsRepository>().ReadAsync(Cancel));

        return (kept.SkipThreshold, kept.SpeechModel?.Value);
    }

    private async Task<ServiceResult<SegmentSettingsInForce>> ChangeAsync(double? threshold, string? model)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<SegmentSettingsService>().ChangeAsync(threshold, model, Cancel);
    }
}

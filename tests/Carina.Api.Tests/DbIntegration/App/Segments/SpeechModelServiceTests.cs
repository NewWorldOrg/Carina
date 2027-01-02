using Carina.Api.Common;
using Carina.Api.Services;
using Carina.Api.Tests.Support;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Api.Tests.DbIntegration.App.Segments;

[Collection(AppDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SpeechModelServiceTests : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly SpeechModel First = MadeUpSpeechModels.First;

    private static readonly SpeechModel Second = MadeUpSpeechModels.Second;

    private readonly SpeechModelsOnDisk files = new();

    private readonly AppDatabase database;

    private readonly RaisedApplication application;

    private Func<Task> inTurn = () => Task.CompletedTask;

    public SpeechModelServiceTests(AppDatabase database)
    {
        this.database = database;
        application = database.Application(
            new HandTurnedClock(),
            "https://screens.example",
            services =>
            {
                services.AddSingleton(new SpeechModels([First, Second]));
                services.AddSingleton(files.Settings);
                RegisteredServices.Wrap<ISegmentSettingsRepository>(services, held => new SettingsReadInTurn(held, () => inTurn()));
            });
    }

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<SegmentSettings>().ExecuteDeleteAsync(Cancel);
        files.Hold(application.Services, First, Second);
    }

    public async Task DisposeAsync()
    {
        await application.DisposeAsync();
        files.Dispose();
    }

    [Fact(DisplayName = "BR-CD-039: a speech model chosen while it is being deleted is refused once the deletion is through, and the one before stays chosen")]
    public async Task AModelChosenWhileItIsBeingDeletedIsRefused()
    {
        (ServiceResult deleted, ServiceResult chosen) = await TheSecondWaitsForTheFirstAsync(DeleteAsync, ChooseAsync);

        Assert.Equal((true, false), (deleted.IsSuccess, chosen.IsSuccess));
        Assert.Null(await KeptAsync());
        Assert.Equal(["first-model.bin"], files.Names);
        Assert.Equal(new SpeechModelInUse(First, true), application.Services.GetRequiredService<SpeechModelBoard>().InUse);
    }

    [Fact(DisplayName = "BR-CD-039: a speech model deleted while it is being chosen is kept as the one chosen")]
    public async Task AModelDeletedWhileItIsBeingChosenIsKept()
    {
        (ServiceResult chosen, ServiceResult deleted) = await TheSecondWaitsForTheFirstAsync(ChooseAsync, DeleteAsync);

        Assert.Equal((true, false), (chosen.IsSuccess, deleted.IsSuccess));
        Assert.Equal(SpeechModelRefusal.Chosen, Assert.IsType<ServiceResult<SpeechModelStanding, SpeechModelRefusal>>(deleted).ErrorType);
        Assert.Equal("second", await KeptAsync());
        Assert.Equal(["first-model.bin", "second-model.bin"], files.Names);
        Assert.Equal(new SpeechModelInUse(Second, true), application.Services.GetRequiredService<SpeechModelBoard>().InUse);
    }

    [Fact(DisplayName = "BR-CD-039: the speech model chosen before is deleted right after the switch to another")]
    public async Task TheModelChosenBeforeIsDeletedRightAfterTheSwitch()
    {
        await ChooseAsync(Second);
        ServiceResult deleted = await DeleteAsync(First);

        Assert.True(deleted.IsSuccess);
        Assert.Equal("second", await KeptAsync());
        Assert.Equal(["second-model.bin"], files.Names);
    }

    private async Task<(ServiceResult First, ServiceResult Second)> TheSecondWaitsForTheFirstAsync(
        Func<SpeechModel, Task<ServiceResult>> first,
        Func<SpeechModel, Task<ServiceResult>> second)
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource going = new(TaskCreationOptions.RunContinuationsAsynchronously);
        inTurn = async () =>
        {
            entered.TrySetResult();
            await going.Task;
        };

        Task<ServiceResult> leading = first(Second);
        await entered.Task.WaitAsync(Eventually.Patience);
        Task<ServiceResult> following = second(Second);
        await Eventually.Yields(WaitingForTheTurnAsync, waiting => waiting is 1, waiting => $"{waiting} waiting", "the second waits for the turn of the first");
        going.SetResult();

        return (await leading.WaitAsync(Eventually.Patience), await following.WaitAsync(Eventually.Patience));
    }

    private async Task<long> WaitingForTheTurnAsync()
    {
        await using NpgsqlConnection connection = await database.OpenConnectionAsync();
        await using NpgsqlCommand waiting = new(
            $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND ((classid::bigint << 32) | objid::bigint) = {SegmentSettingsRepository.WriterLock} AND database = (SELECT oid FROM pg_database WHERE datname = current_database())",
            connection);

        return (long)(await waiting.ExecuteScalarAsync(Cancel))!;
    }

    private async Task<string?> KeptAsync()
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<ISegmentSettingsRepository>().ReadAsync(Cancel))?.SpeechModel?.Value;
    }

    private async Task<ServiceResult> ChooseAsync(SpeechModel model)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<SegmentSettingsService>().ChangeAsync(null, model.Id.Value, Cancel);
    }

    private async Task<ServiceResult> DeleteAsync(SpeechModel model)
    {
        await using AsyncServiceScope scope = application.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<SpeechModelService>().DeleteAsync(model.Id.Value, Cancel);
    }
}

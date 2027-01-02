using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Auth;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class KnownRecordingDisksTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private const string NothingListensHere =
        "Host=127.0.0.1;Port=1;Database=carina;Username=carina;Password=nobody-answers;Timeout=2";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot ShelfA = new("shelf-a-0a1b2c3d");

    public async Task InitializeAsync()
    {
        await using ServiceProvider container = database.Infrastructure();
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await clearing.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<RecordingDisk>().ExecuteDeleteAsync(Cancel);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact(DisplayName = "a process that stopped right after the row was written starts again answering with the same path, before any driver has answered")]
    public async Task AProcessThatStoppedRightAfterTheWriteAnswersWithTheSamePathWhenStartedAgain()
    {
        string? before;

        await using (ServiceProvider stopped = database.Infrastructure())
        {
            await stopped.GetRequiredService<KnownRecordingDisks>().StartAsync(Cancel);
            await stopped.GetRequiredService<KnownRecordingDisks>().StorageAnsweredAsync(
                [
                    new StorageRootDto { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true },
                    new StorageRootDto { Name = "shelf-a-0a1b2c3d", Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9, Writable = true },
                ],
                Cancel);
            before = stopped.GetRequiredService<IOutputRootMounts>().WhereIs(ShelfA);
        }

        await using ServiceProvider started = database.Infrastructure();
        bool nowhereBeforeTheStart = started.GetRequiredService<IOutputRootMounts>().WhereIs(ShelfA) is null;
        await started.GetRequiredService<KnownRecordingDisks>().StartAsync(Cancel);

        Assert.Equal("/srv/disks/shelf-a/carina", before);
        Assert.True(nowhereBeforeTheStart);
        Assert.Equal(before, started.GetRequiredService<IOutputRootMounts>().WhereIs(ShelfA));
        Assert.Equal(
            ["shelf-a-0a1b2c3d"],
            started.GetRequiredService<IOutputRootMounts>().All().Select(mounted => mounted.Root.Value));
    }

    [Fact(DisplayName = "a database that cannot be reached stops neither the start nor an answer of the driver, and nothing is held")]
    public async Task ADatabaseThatCannotBeReachedStopsNeitherTheStartNorAnAnswer()
    {
        await using ServiceProvider container = RepositoryDatabase.Container(NothingListensHere, SealingKeys.Fresh(), _ => { });
        KnownRecordingDisks disks = container.GetRequiredService<KnownRecordingDisks>();

        await disks.StartAsync(Cancel);
        await disks.StorageAnsweredAsync(
            [new StorageRootDto { Name = "shelf-a-0a1b2c3d", Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9, Writable = true }],
            Cancel);

        Assert.Empty(disks.Held);
        Assert.Null(container.GetRequiredService<IOutputRootMounts>().WhereIs(ShelfA));
    }
}

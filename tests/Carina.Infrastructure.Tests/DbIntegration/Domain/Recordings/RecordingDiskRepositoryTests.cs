using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Fixtures.Recordings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class RecordingDiskRepositoryTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2026, 9, 2, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await clearing.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<RecordingDisk>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "a database nobody has added a disk to holds no row, the one of the configured root included")]
    public async Task ADatabaseNobodyAddedADiskToHoldsNoRow() => Assert.Empty(await ListAsync());

    [Fact(DisplayName = "the rows are read back as written, by name, with and without a folder")]
    public async Task TheRowsAreReadBackAsWritten()
    {
        await SaveAsync(
            RecordingDisk.Rehydrate(new OutputRoot("shelf-a-0a1b2c3d"), new DiskFolder("棚 その1"), inUse: true, isFixed: true, Noon),
            RecordingDisk.Rehydrate(new OutputRoot("primary"), null, inUse: false, isFixed: false, Noon.AddHours(1)));

        Assert.Equal(
            [("primary", null, false, false, Noon.AddHours(1)), ("shelf-a-0a1b2c3d", "棚 その1", true, true, Noon)],
            (await ListAsync()).Select(Read));
    }

    [Fact(DisplayName = "writing a row a second time rewrites it rather than adding one")]
    public async Task WritingARowASecondTimeRewritesIt()
    {
        RecordingDisk found = RecordingDisk.Found(new OutputRoot("shelf-a-0a1b2c3d"), new DiskFolder("shelf-a"), Noon);
        await SaveAsync(found);
        await SaveAsync(found);
        await SaveAsync(found.SeenIn(new DiskFolder("shelf-z"), Noon.AddHours(2)));

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-z", false, false, Noon.AddHours(2))], (await ListAsync()).Select(Read));
    }

    [Fact(DisplayName = "a second writer waits for the turn of the first, so neither writes over what the other read")]
    public async Task ASecondWriterWaitsForTheTurnOfTheFirst()
    {
        await using AsyncServiceScope first = container.CreateAsyncScope();
        await using AsyncServiceScope second = container.CreateAsyncScope();
        CarinaDbContext holding = first.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await using IDbContextTransaction held = await holding.Database.BeginTransactionAsync(Cancel);
        await Disks(first).TakeTurnAsync(Cancel);

        Task waiting = Task.Run(
            async () =>
            {
                CarinaDbContext later = second.ServiceProvider.GetRequiredService<CarinaDbContext>();
                await using IDbContextTransaction turn = await later.Database.BeginTransactionAsync(Cancel);
                await Disks(second).TakeTurnAsync(Cancel);
                await turn.CommitAsync(Cancel);
            },
            Cancel);

        Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromMilliseconds(300), Cancel)));

        await held.CommitAsync(Cancel);
        await waiting.WaitAsync(TimeSpan.FromSeconds(30), Cancel);
    }

    [Fact(DisplayName = "9.3: the recordings pointing at each disk are counted with their sizes summed and those still being written told apart")]
    public async Task TheRecordingsOnEachDiskAreCounted()
    {
        await RecordingMatrix.LaidAsync(
            container,
            [
                recording => RecordingMatrix.Settled(recording, RecordingOutcome.Complete),
                recording => RecordingMatrix.Settled(recording, RecordingOutcome.Failed),
                recording => recording,
            ]);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<DiskTally> counted = await Disks(reading).TallyAsync(Cancel);

        Assert.Equal(
            [new DiskTally(RecordingMatrix.Bulk, 3, 1_000, 1), new DiskTally(RecordingMatrix.Spare, 3, 1_000, 1)],
            counted.OrderBy(tally => tally.Disk.Value, StringComparer.Ordinal));
    }

    [Fact(DisplayName = "9.3: a disk no recording points at is not counted")]
    public async Task ADiskNoRecordingPointsAtIsNotCounted()
    {
        await RecordingMatrix.LaidAsync(container, []);
        await SaveAsync(RecordingDisk.Found(new OutputRoot("shelf-a-0a1b2c3d"), new DiskFolder("shelf-a"), Noon));

        await using AsyncServiceScope reading = container.CreateAsyncScope();

        Assert.Empty(await Disks(reading).TallyAsync(Cancel));
    }

    private static IRecordingDiskRepository Disks(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRecordingDiskRepository>();

    private async Task SaveAsync(params RecordingDisk[] disks)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await Disks(writing).SaveAsync(disks, Cancel);
    }

    private async Task<IReadOnlyList<RecordingDisk>> ListAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await Disks(reading).ListAsync(Cancel);
    }

    private static (string Name, string? Folder, bool InUse, bool Fixed, DateTime ChangedAt) Read(RecordingDisk disk)
        => (disk.Name.Value, disk.Folder?.Value, disk.InUse, disk.Fixed, disk.ChangedAt);
}

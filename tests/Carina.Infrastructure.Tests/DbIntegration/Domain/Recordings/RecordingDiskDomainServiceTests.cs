using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Recordings;

[Trait("Category", "DbIntegration")]
public sealed class RecordingDiskDomainServiceTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Before = new(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    public async Task InitializeAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await clearing.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<RecordingDisk>().ExecuteDeleteAsync(Cancel);
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "the first answer after an update adds the found disks and no row for the configured root, which stays the one in use")]
    public async Task TheFirstAnswerAddsTheFoundDisksAndNoRowForTheConfiguredRoot()
    {
        IReadOnlyList<RecordingDisk> after = await AbsorbAsync(DiskSightings.In(
        [
            new StorageRootDto { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true },
            new StorageRootDto { Name = "shelf-a-0a1b2c3d", Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9 },
        ]));

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", false)], after.Select(Read));
        Assert.Equal(after.Select(Read), (await ListAsync()).Select(Read));
    }

    [Fact(DisplayName = "the same answer arriving twice leaves the row as the first one wrote it")]
    public async Task TheSameAnswerArrivingTwiceLeavesTheRowAsFirstWritten()
    {
        IReadOnlyList<RecordingDisk> first = await AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")]);
        IReadOnlyList<RecordingDisk> second = await AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")]);

        Assert.Equal(first.Select(disk => disk.ChangedAt), second.Select(disk => disk.ChangedAt));
        Assert.Single(second);
    }

    [Fact(DisplayName = "two disks that changed places end in each other's folder under the index that keeps a folder to one disk")]
    public async Task TwoDisksThatChangedPlacesEndInEachOthersFolder()
    {
        await SaveAsync(Row("one-11223344", "shelf-a", inUse: true), Row("two-55667788", "shelf-b", inUse: false));

        IReadOnlyList<RecordingDisk> after = await AbsorbAsync([Seen("one-11223344", "shelf-b"), Seen("two-55667788", "shelf-a")]);

        Assert.Equal([("one-11223344", "shelf-b", true), ("two-55667788", "shelf-a", false)], after.Select(Read));
    }

    [Fact(DisplayName = "a folder that went to a disk of another name leaves the old row without a folder and with its switch")]
    public async Task AFolderThatWentToAnotherDiskLeavesTheOldRowWithoutOne()
    {
        await SaveAsync(Row("old-11223344", "shelf-a", inUse: true));

        IReadOnlyList<RecordingDisk> after = await AbsorbAsync([Seen("new-55667788", "shelf-a")]);

        Assert.Equal([("new-55667788", "shelf-a", false), ("old-11223344", null, true)], after.Select(Read));
    }

    [Fact(DisplayName = "the same answer taken in by two at once writes one row and refuses neither")]
    public async Task TheSameAnswerTakenInByTwoAtOnceWritesOneRow()
    {
        Task<IReadOnlyList<RecordingDisk>>[] both =
        [
            Task.Run(() => AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")]), Cancel),
            Task.Run(() => AbsorbAsync([Seen("shelf-a-0a1b2c3d", "shelf-a")]), Cancel),
        ];

        await Task.WhenAll(both);

        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", false)], (await ListAsync()).Select(Read));
    }

    private async Task<IReadOnlyList<RecordingDisk>> AbsorbAsync(IReadOnlyList<DiskSighting> seen)
    {
        await using AsyncServiceScope absorbing = container.CreateAsyncScope();

        return await absorbing.ServiceProvider.GetRequiredService<RecordingDiskDomainService>().AbsorbAsync(seen, Cancel);
    }

    private async Task SaveAsync(params RecordingDisk[] disks)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        await writing.ServiceProvider.GetRequiredService<IRecordingDiskRepository>().SaveAsync(disks, Cancel);
    }

    private async Task<IReadOnlyList<RecordingDisk>> ListAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<IRecordingDiskRepository>().ListAsync(Cancel);
    }

    private static DiskSighting Seen(string name, string folder) => new(new OutputRoot(name), new DiskFolder(folder));

    private static RecordingDisk Row(string name, string folder, bool inUse)
        => RecordingDisk.Rehydrate(new OutputRoot(name), new DiskFolder(folder), inUse, isFixed: false, Before);

    private static (string Name, string? Folder, bool InUse) Read(RecordingDisk disk)
        => (disk.Name.Value, disk.Folder?.Value, disk.InUse);
}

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

    private static readonly ConfiguredRoots Known = new(new OutputRoot("primary"), []);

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

    [Fact(DisplayName = "5.2: fixing another disk lets go of the first under the index that keeps the fixing to one disk")]
    public async Task FixingAnotherDiskLetsGoOfTheFirst()
    {
        await SaveAsync(Row("one-11223344", "shelf-a", inUse: true), Row("two-55667788", "shelf-b", inUse: true));

        await WithAsync(disks => disks.FixAsync(new OutputRoot("one-11223344"), Known, Cancel));
        DiskChange moved = await WithAsync(disks => disks.FixAsync(new OutputRoot("two-55667788"), Known, Cancel));
        DiskChange back = await WithAsync(disks => disks.FixAsync(new OutputRoot("one-11223344"), Known, Cancel));

        Assert.Equal([("one-11223344", false), ("two-55667788", true)], moved.Rows.Select(disk => (disk.Name.Value, disk.Fixed)));
        Assert.Equal([("one-11223344", true), ("two-55667788", false)], (await ListAsync()).Select(disk => (disk.Name.Value, disk.Fixed)));
        Assert.Null(back.Refusal);
    }

    [Fact(DisplayName = "5.2: switching the fixed disk off is written with the fixing let go, as the table asks of a disk not in use")]
    public async Task SwitchingTheFixedDiskOffIsWrittenWithTheFixingLetGo()
    {
        await SaveAsync(Row("one-11223344", "shelf-a", inUse: true));
        await WithAsync(disks => disks.FixAsync(new OutputRoot("one-11223344"), Known, Cancel));

        DiskChange off = await WithAsync(disks => disks.SwitchAsync(new OutputRoot("one-11223344"), false, Known, Cancel));

        Assert.Null(off.Refusal);
        Assert.Equal([("one-11223344", "shelf-a", false)], (await ListAsync()).Select(Read));
        Assert.DoesNotContain(await ListAsync(), disk => disk.Fixed);
    }

    [Fact(DisplayName = "9.3: two who switch the last two disks off at once leave one of them in use, and one of the two is told it is the last")]
    public async Task TwoWhoSwitchTheLastTwoDisksOffAtOnceLeaveOneInUse()
    {
        await SaveAsync(
            RecordingDisk.Configured(new OutputRoot("primary"), inUse: false, Before),
            Row("one-11223344", "shelf-a", inUse: true),
            Row("two-55667788", "shelf-b", inUse: true));

        DiskChange[] both = await Task.WhenAll(
            Task.Run(() => WithAsync(disks => disks.SwitchAsync(new OutputRoot("one-11223344"), false, Known, Cancel)), Cancel),
            Task.Run(() => WithAsync(disks => disks.SwitchAsync(new OutputRoot("two-55667788"), false, Known, Cancel)), Cancel));

        Assert.Single(both, change => change.Refusal is DiskChangeRefusal.LastOne);
        Assert.Single(both, change => change.Refusal is null);
        Assert.Single(await ListAsync(), disk => disk.InUse);
    }

    [Fact(DisplayName = "4.3: the same disk used by two at once is written once, in use")]
    public async Task TheSameDiskUsedByTwoAtOnceIsWrittenOnce()
    {
        DiskChange[] both = await Task.WhenAll(
            Task.Run(() => WithAsync(disks => disks.UseAsync(Seen("shelf-a-0a1b2c3d", "shelf-a"), Cancel)), Cancel),
            Task.Run(() => WithAsync(disks => disks.UseAsync(Seen("shelf-a-0a1b2c3d", "shelf-a"), Cancel)), Cancel));

        Assert.All(both, change => Assert.Null(change.Refusal));
        Assert.Equal([("shelf-a-0a1b2c3d", "shelf-a", true)], (await ListAsync()).Select(Read));
    }

    [Fact(DisplayName = "the fixed disk in use under a name this process uses for another place is switched off and unfixed in one write the table accepts, and the second asking writes nothing")]
    public async Task TheFixedDiskUnderATakenNameIsSwitchedOffAndUnfixed()
    {
        ReservedDiskNames taken = new([new OutputRoot("primary")], [new OutputRoot("encoded")]);
        await SaveAsync(Row("encoded", "shelf-a", inUse: true), Row("two-55667788", "shelf-b", inUse: true));
        await WithAsync(disks => disks.FixAsync(new OutputRoot("encoded"), Known, Cancel));

        IReadOnlyList<RecordingDisk> after = await SetAsideAsync(taken);
        IReadOnlyList<RecordingDisk> again = await SetAsideAsync(taken);

        Assert.Equal(
            [("encoded", "shelf-a", false, false), ("two-55667788", "shelf-b", true, false)],
            after.Select(disk => (disk.Name.Value, disk.Folder?.Value, disk.InUse, disk.Fixed)));
        Assert.Equal(after.Select(disk => disk.ChangedAt), again.Select(disk => disk.ChangedAt));
        Assert.Equal(after.Select(Read), (await ListAsync()).Select(Read));
    }

    private async Task<IReadOnlyList<RecordingDisk>> SetAsideAsync(ReservedDiskNames taken)
    {
        await using AsyncServiceScope settingAside = container.CreateAsyncScope();

        return await settingAside.ServiceProvider.GetRequiredService<RecordingDiskDomainService>().SetAsideAsync(taken, Cancel);
    }

    private async Task<DiskChange> WithAsync(Func<RecordingDiskDomainService, Task<DiskChange>> asked)
    {
        await using AsyncServiceScope changing = container.CreateAsyncScope();

        return await asked(changing.ServiceProvider.GetRequiredService<RecordingDiskDomainService>());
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

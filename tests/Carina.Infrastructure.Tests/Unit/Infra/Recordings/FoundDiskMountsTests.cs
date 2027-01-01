using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class FoundDiskMountsTests : IAsyncDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot ShelfA = new("shelf-a-0a1b2c3d");

    private readonly RecordingDiskShelf shelf = new();

    private readonly ScriptedDriverClient driver = new();

    private readonly HeldDriverObservation status = new()
    {
        Current = DriverObservation.Of(
            FakeDriver.HelloFor("instance-a", capabilities: [DriverCapabilities.Storage, DriverCapabilities.RecordingDisks]),
            []),
    };

    public ValueTask DisposeAsync() => shelf.DisposeAsync();

    [Fact(DisplayName = "a found disk is at the room of recordings in its folder under the folder of disks")]
    public async Task AFoundDiskIsAtItsRoomUnderTheFolderOfDisks()
    {
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a"), RecordingDiskShelf.Row("gone-11223344", null, inUse: true));
        FoundDiskMounts mounts = await StartedAsync();

        Assert.Equal("/srv/made-up/disks/shelf-a/carina", mounts.WhereIs(ShelfA));
        Assert.Null(mounts.WhereIs(new OutputRoot("gone-11223344")));
        Assert.Null(mounts.WhereIs(new OutputRoot("never-seen")));
        Assert.Equal(
            [("shelf-a-0a1b2c3d", "/srv/made-up/disks/shelf-a/carina")],
            mounts.All().Select(mounted => (mounted.Root.Value, mounted.Path)));
    }

    [Fact(DisplayName = "looking again asks the driver once, rewrites the row whose folder changed, and answers with the new path")]
    public async Task LookingAgainAnswersWithTheFolderTheDriverNowNames()
    {
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        FoundDiskMounts mounts = await StartedAsync();
        Answering(RecordingDiskShelf.Configured("primary"), RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-b"));

        OutputRootSecondLook look = await mounts.LookAgainAsync(ShelfA, Cancel);

        Assert.Equal(
            (SecondLookStanding.Seen, "/srv/made-up/disks/shelf-b/carina"),
            (look.Standing, look.Path));
        Assert.Equal(1, driver.StorageReads);
        Assert.Equal("/srv/made-up/disks/shelf-b/carina", mounts.WhereIs(ShelfA));
        Assert.Equal(
            [("shelf-a-0a1b2c3d", "shelf-b", true)],
            (await shelf.Table.ListAsync(Cancel)).Select(RecordingDiskShelf.Read));
    }

    [Fact(DisplayName = "a name the table never held is found by looking again")]
    public async Task ANameTheTableNeverHeldIsFoundByLookingAgain()
    {
        FoundDiskMounts mounts = await StartedAsync();
        Answering(RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a"));

        OutputRootSecondLook look = await mounts.LookAgainAsync(ShelfA, Cancel);

        Assert.Equal((SecondLookStanding.Seen, "/srv/made-up/disks/shelf-a/carina"), (look.Standing, look.Path));
        Assert.Equal(look.Path, mounts.WhereIs(ShelfA));
    }

    [Fact(DisplayName = "the driver is asked again no more than once a minute, and the answer it gave stands in between")]
    public async Task TheDriverIsAskedAgainNoMoreThanOnceAMinute()
    {
        FoundDiskMounts mounts = await StartedAsync();
        Answering(RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a"));

        await mounts.LookAgainAsync(ShelfA, Cancel);
        shelf.Clock.Wind(FoundDiskMounts.RestBetweenLooks - TimeSpan.FromTicks(1));
        Answering(RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-b"));
        OutputRootSecondLook within = await mounts.LookAgainAsync(ShelfA, Cancel);
        int askedWithin = driver.StorageReads;
        shelf.Clock.Wind(TimeSpan.FromTicks(1));
        OutputRootSecondLook after = await mounts.LookAgainAsync(ShelfA, Cancel);

        Assert.Equal(TimeSpan.FromMinutes(1), FoundDiskMounts.RestBetweenLooks);
        Assert.Equal(1, askedWithin);
        Assert.Equal("/srv/made-up/disks/shelf-a/carina", within.Path);
        Assert.Equal(2, driver.StorageReads);
        Assert.Equal("/srv/made-up/disks/shelf-b/carina", after.Path);
    }

    [Fact(DisplayName = "a disk the driver's answer does not name is unseen")]
    public async Task ADiskTheAnswerDoesNotNameIsUnseen()
    {
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        FoundDiskMounts mounts = await StartedAsync();
        Answering(RecordingDiskShelf.Configured("primary"));

        OutputRootSecondLook look = await mounts.LookAgainAsync(ShelfA, Cancel);

        Assert.Equal(SecondLookStanding.Unseen, look.Standing);
        Assert.Null(look.Path);
        Assert.Equal("/srv/made-up/disks/shelf-a/carina", mounts.WhereIs(ShelfA));
    }

    [Fact(DisplayName = "a driver that could not be reached leaves the look unanswered, and is not tried again within the minute")]
    public async Task ADriverThatCouldNotBeReachedLeavesTheLookUnanswered()
    {
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        FoundDiskMounts mounts = await StartedAsync();
        driver.StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");

        OutputRootSecondLook first = await mounts.LookAgainAsync(ShelfA, Cancel);
        OutputRootSecondLook second = await mounts.LookAgainAsync(ShelfA, Cancel);

        Assert.Equal(
            (SecondLookStanding.Unanswered, SecondLookStanding.Unanswered),
            (first.Standing, second.Standing));
        Assert.Equal(1, driver.StorageReads);
        Assert.Equal("/srv/made-up/disks/shelf-a/carina", mounts.WhereIs(ShelfA));
    }

    [Fact(DisplayName = "a driver that is not connected is not asked, and the look is unanswered")]
    public async Task ADriverThatIsNotConnectedIsNotAsked()
    {
        FoundDiskMounts mounts = await StartedAsync();
        status.Current = DriverObservation.NotConnected;

        OutputRootSecondLook look = await mounts.LookAgainAsync(ShelfA, Cancel);

        Assert.Equal(SecondLookStanding.Unanswered, look.Standing);
        Assert.Equal(0, driver.StorageReads);
    }

    [Fact(DisplayName = "an older driver, which does not declare recordingDisks, is not asked: the look answers with what the table already held")]
    public async Task AnOlderDriverIsNotAsked()
    {
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        FoundDiskMounts mounts = await StartedAsync();
        status.Current = DriverObservation.Of(
            FakeDriver.HelloFor("instance-old", capabilities: [DriverCapabilities.Storage]),
            []);
        Answering(RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-b"));

        OutputRootSecondLook known = await mounts.LookAgainAsync(ShelfA, Cancel);
        OutputRootSecondLook unknown = await mounts.LookAgainAsync(new OutputRoot("never-seen"), Cancel);

        Assert.Equal((SecondLookStanding.NotAsked, "/srv/made-up/disks/shelf-a/carina"), (known.Standing, known.Path));
        Assert.Equal((SecondLookStanding.NotAsked, null), (unknown.Standing, unknown.Path));
        Assert.Equal(0, driver.StorageReads);
        Assert.Equal(0, shelf.Table.Saves);
    }

    [Theory(DisplayName = "a row that already carries a name this process uses for another place leads to no path: it is not among the mounts, not found by name, and the driver is not asked about it")]
    [InlineData("encoded")]
    [InlineData("thumbnails")]
    [InlineData("Captions")]
    [InlineData("primary")]
    public async Task ARowUnderATakenNameLeadsToNoPath(string taken)
    {
        shelf.Table.Hold(RecordingDiskShelf.Row(taken, "shelf-b"), RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a", inUse: true));
        FoundDiskMounts mounts = await StartedAsync(new ReservedDiskNames(
            [new OutputRoot("primary")],
            [new OutputRoot("encoded"), new OutputRoot("thumbnails"), new OutputRoot("captions")]));
        Answering(RecordingDiskShelf.Configured("primary"), RecordingDiskShelf.Found(taken, "shelf-b"));

        OutputRootSecondLook look = await mounts.LookAgainAsync(new OutputRoot(taken), Cancel);

        Assert.Equal(
            [("shelf-a-0a1b2c3d", "/srv/made-up/disks/shelf-a/carina")],
            mounts.All().Select(mounted => (mounted.Root.Value, mounted.Path)));
        Assert.Null(mounts.WhereIs(new OutputRoot(taken)));
        Assert.Equal((SecondLookStanding.NotAsked, null), (look.Standing, look.Path));
        Assert.Equal(0, driver.StorageReads);
    }

    private void Answering(params StorageRootDto[] roots)
        => driver.StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached(roots);

    private Task<FoundDiskMounts> StartedAsync() => StartedAsync(RecordingDiskShelf.Reserving("primary"));

    private async Task<FoundDiskMounts> StartedAsync(ReservedDiskNames reserved)
    {
        KnownRecordingDisks disks = shelf.Keeper(reserved);
        await disks.StartAsync(Cancel);

        return new FoundDiskMounts(
            disks,
            reserved,
            RecordingSettings.Default with { DisksFolder = RecordingDiskShelf.DisksFolder },
            driver,
            status,
            shelf.Clock);
    }
}

using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingSourcesTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly RecordingFileName Kept = RecordingFileName.For(RecordingId.New(), ".ts");

    private readonly TempTree primary = new();

    private readonly TempTree disks = new();

    private readonly HeldOutputRootMounts mounts = new();

    private readonly HandTurnedClock clock = new();

    public void Dispose()
    {
        primary.Dispose();
        disks.Dispose();
    }

    [Fact(DisplayName = "the roots within reach are the ones whose folder is there now: a disk that was taken away drops out, and is back as soon as its folder is")]
    public async Task TheRootsWithinReachAreTheOnesWhoseFolderIsThere()
    {
        mounts.Hold(new StorageRootPath(Primary, primary.Root), new StorageRootPath(Shelf, RoomOf("shelf-a")));
        RecordingSources sources = Sources();

        IReadOnlyList<OutputRoot> away = await sources.WithinReachAsync(Cancel);
        disks.HoldingDirectory("shelf-a/carina");
        IReadOnlyList<OutputRoot> back = await sources.WithinReachAsync(Cancel);

        Assert.Equal([Primary], away);
        Assert.Equal([Primary, Shelf], back);
    }

    [Fact(DisplayName = "a recording that is where the table says is found there, and the driver is not asked")]
    public async Task ARecordingWhereTheTableSaysIsFoundWithoutAsking()
    {
        disks.Holding($"shelf-a/carina/{Kept.Value}", 4);
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));

        RecordingSource found = await Sources().FindAsync(Shelf, Kept, Cancel);

        Assert.Equal(RecordingSourceStanding.Found, found.Standing);
        Assert.Equal(Path.Combine(RoomOf("shelf-a"), Kept.Value), found.File!.FullName);
        Assert.Empty(mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "a root nothing tells this process the place of is out of reach")]
    public async Task ARootWithNoPlaceIsOutOfReach()
    {
        RecordingSources sources = Sources();

        RecordingSource found = await sources.FindAsync(Shelf, Kept, Cancel);

        Assert.Equal(RecordingSourceStanding.OutOfReach, found.Standing);
        Assert.Null(found.File);
    }

    [Fact(DisplayName = "a disk whose folder is gone is out of reach without the driver being asked, whether or not the driver would have answered")]
    public async Task ADiskWhoseFolderIsGoneIsOutOfReachWithoutAsking()
    {
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(RoomOf("shelf-a"));

        RecordingSource found = await Sources().FindAsync(Shelf, Kept, Cancel);

        Assert.Equal(RecordingSourceStanding.OutOfReach, found.Standing);
        Assert.Empty(mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "a file missing from a folder that is there is not there when the root is a configured one or the driver is an older one that is not asked")]
    public async Task AFileMissingFromAFolderThatIsThereIsNotThereWhenNobodyIsAsked()
    {
        mounts.Hold(new StorageRootPath(Primary, primary.Root));

        RecordingSource found = await Sources().FindAsync(Primary, Kept, Cancel);

        Assert.Equal((RecordingSourceStanding.NotThere, false), (found.Standing, found.DiskIsConfirmed));
        Assert.Equal([Primary], mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "a file missing from the folder the table names is looked for where the driver now says the disk is, and found there")]
    public async Task AFileIsFoundWhereTheDriverNowSaysTheDiskIs()
    {
        disks.HoldingDirectory("shelf-a/carina");
        disks.Holding($"shelf-b/carina/{Kept.Value}", 4);
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(RoomOf("shelf-b"));

        RecordingSource found = await Sources().FindAsync(Shelf, Kept, Cancel);

        Assert.Equal(RecordingSourceStanding.Found, found.Standing);
        Assert.Equal(Path.Combine(RoomOf("shelf-b"), Kept.Value), found.File!.FullName);
        Assert.Equal([Shelf], mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "a file missing from the folder the driver too says the disk is in is not there")]
    public async Task AFileMissingWhereTheDriverSaysTheDiskIsIsNotThere()
    {
        disks.HoldingDirectory("shelf-a/carina");
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(RoomOf("shelf-a"));

        RecordingSource found = await Sources().FindAsync(Shelf, Kept, Cancel);

        Assert.Equal((RecordingSourceStanding.NotThere, true), (found.Standing, found.DiskIsConfirmed));
    }

    [Fact(DisplayName = "a disk the driver now names in another folder is not there when that folder is there without the file, and out of reach when this process cannot see that folder")]
    public async Task ADiskNamedInAnotherFolderWithoutTheFile()
    {
        disks.HoldingDirectory("shelf-a/carina");
        disks.HoldingDirectory("shelf-b/carina");
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(RoomOf("shelf-b"));
        RecordingSource seenEmpty = await Sources().FindAsync(Shelf, Kept, Cancel);
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(RoomOf("shelf-c"));

        RecordingSource unseenFolder = await Sources().FindAsync(Shelf, Kept, Cancel);

        Assert.Equal((RecordingSourceStanding.NotThere, true), (seenEmpty.Standing, seenEmpty.DiskIsConfirmed));
        Assert.Equal(RecordingSourceStanding.OutOfReach, unseenFolder.Standing);
    }

    [Theory(DisplayName = "a folder that is there without the file, on a disk the driver does not name or while the driver does not answer, is a disk out of reach and not a file that is lost")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADiskTheDriverDoesNotNameOrDoesNotAnswerForIsOutOfReach(bool answered)
    {
        disks.HoldingDirectory("shelf-a/carina");
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => answered ? OutputRootSecondLook.Unseen : OutputRootSecondLook.Unanswered;

        RecordingSource found = await Sources().FindAsync(Shelf, Kept, Cancel);

        Assert.Equal(RecordingSourceStanding.OutOfReach, found.Standing);
    }

    [Fact(DisplayName = "a root found out of reach is left out of the roots within reach for a minute, so the job behind is taken, and is offered again after it")]
    public async Task ARootFoundOutOfReachIsSetAsideForAMinute()
    {
        disks.HoldingDirectory("shelf-a/carina");
        mounts.Hold(new StorageRootPath(Primary, primary.Root), new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => OutputRootSecondLook.Unseen;
        RecordingSources sources = Sources();
        IReadOnlyList<OutputRoot> before = await sources.WithinReachAsync(Cancel);

        await sources.FindAsync(Shelf, Kept, Cancel);
        IReadOnlyList<OutputRoot> justAfter = await sources.WithinReachAsync(Cancel);
        clock.Turn(RecordingSources.SetAsideFor - TimeSpan.FromTicks(1));
        IReadOnlyList<OutputRoot> within = await sources.WithinReachAsync(Cancel);
        clock.Turn(TimeSpan.FromTicks(1));
        IReadOnlyList<OutputRoot> after = await sources.WithinReachAsync(Cancel);

        Assert.Equal(TimeSpan.FromMinutes(1), RecordingSources.SetAsideFor);
        Assert.Equal([Primary, Shelf], before);
        Assert.Equal([Primary], justAfter);
        Assert.Equal([Primary], within);
        Assert.Equal([Primary, Shelf], after);
    }

    [Fact(DisplayName = "a process that stopped right after it set a root aside remembers nothing: the root is within reach again, and is found out of reach again when asked")]
    public async Task AProcessThatStoppedRemembersNoRootSetAside()
    {
        disks.HoldingDirectory("shelf-a/carina");
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        mounts.SecondLook = _ => OutputRootSecondLook.Unanswered;
        await Sources().FindAsync(Shelf, Kept, Cancel);
        RecordingSources started = Sources();

        IReadOnlyList<OutputRoot> offered = await started.WithinReachAsync(Cancel);
        RecordingSource again = await started.FindAsync(Shelf, Kept, Cancel);

        Assert.Equal([Shelf], offered);
        Assert.Equal(RecordingSourceStanding.OutOfReach, again.Standing);
        Assert.Empty(await started.WithinReachAsync(Cancel));
    }

    [Fact(DisplayName = "a disk that does not answer is out of reach and is set aside, and the disks that answer stay within reach")]
    public async Task ADiskThatDoesNotAnswerIsOutOfReachAndTheOthersAreNot()
    {
        disks.Holding($"shelf-a/carina/{Kept.Value}", 4);
        primary.Holding(Kept.Value, 4);
        mounts.Hold(new StorageRootPath(Primary, primary.Root), new StorageRootPath(Shelf, RoomOf("shelf-a")));
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Shelf);
        RecordingSources sources = new(mounts, silent.Reads, clock);

        IReadOnlyList<OutputRoot> withinReach = await sources.WithinReachAsync(Cancel);

        Assert.Equal([Primary], withinReach);
        Assert.Equal([Primary], sources.NotSetAside([Primary, Shelf]));
        Assert.Equal(RecordingSourceStanding.Found, (await sources.FindAsync(Primary, Kept, Cancel)).Standing);
    }

    [Fact(DisplayName = "a recording on a disk that does not answer is out of reach rather than not there, and the driver is not asked")]
    public async Task ARecordingOnADiskThatDoesNotAnswerIsOutOfReach()
    {
        disks.Holding($"shelf-a/carina/{Kept.Value}", 4);
        mounts.Hold(new StorageRootPath(Shelf, RoomOf("shelf-a")));
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Shelf);
        RecordingSources sources = new(mounts, silent.Reads, clock);

        RecordingSource found = await sources.FindAsync(Shelf, Kept, Cancel);

        Assert.Equal(RecordingSourceStanding.OutOfReach, found.Standing);
        Assert.Empty(mounts.LookedAgainAt);
        Assert.Empty(sources.NotSetAside([Shelf]));
    }

    private RecordingSources Sources() => new(mounts, new BoundedDiskReads(TimeProvider.System), clock);

    private string RoomOf(string folder) => disks.Under(folder, "carina");
}

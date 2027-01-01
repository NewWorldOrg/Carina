using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class LocalRecordingFileWeigherTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly OutputRoot ShelfA = new("shelf-a-0a1b2c3d");

    private readonly string root = Directory.CreateTempSubdirectory("carina-weigh").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task AFileOnTheDiskWeighsWhatTheDiskSays()
    {
        RecordingFileName name = Named();
        await File.WriteAllBytesAsync(Path.Combine(root, name.Value), new byte[188 * 3], Cancel);

        Assert.Equal(564, (await Weigher().WeighAsync(new OutputRoot("primary"), name, Cancel)).Bytes);
    }

    [Fact]
    public async Task AFileThatIsThereAndEmptyWeighsNothingRatherThanReadingAsUnread()
    {
        RecordingFileName name = Named();
        await File.WriteAllBytesAsync(Path.Combine(root, name.Value), [], Cancel);

        Assert.Equal(0, (await Weigher().WeighAsync(new OutputRoot("primary"), name, Cancel)).Bytes);
    }

    [Fact]
    public async Task AFileThatIsNotThereIsUnreadRatherThanEmpty()
        => Assert.Null((await Weigher().WeighAsync(new OutputRoot("primary"), Named(), Cancel)).Bytes);

    [Fact]
    public async Task ARootNothingSaysWhereToFindIsUnreadRatherThanEmpty()
    {
        RecordingFileName name = Named();
        await File.WriteAllBytesAsync(Path.Combine(root, name.Value), new byte[188], Cancel);

        Assert.Null((await Weigher().WeighAsync(new OutputRoot("bulk"), name, Cancel)).Bytes);
    }

    [Fact]
    public async Task ADirectoryWhereTheFileShouldBeIsUnreadRatherThanEmpty()
    {
        RecordingFileName name = Named();
        Directory.CreateDirectory(Path.Combine(root, name.Value));

        Assert.Null((await Weigher().WeighAsync(new OutputRoot("primary"), name, Cancel)).Bytes);
    }

    [Fact]
    public async Task AFileOnTheDiskWasLastWrittenWhenTheDiskSays()
    {
        RecordingFileName name = Named();
        string path = Path.Combine(root, name.Value);
        DateTime written = new(2026, 8, 26, 20, 10, 0, 80, DateTimeKind.Utc);
        await File.WriteAllBytesAsync(path, new byte[188], Cancel);
        File.SetLastWriteTimeUtc(path, written);

        Assert.Equal(written, await Weigher().LastWrittenAsync(new OutputRoot("primary"), name, Cancel));
    }

    [Fact]
    public async Task AFileThatIsNotThereWasNeverWritten()
        => Assert.Null(await Weigher().LastWrittenAsync(new OutputRoot("primary"), Named(), Cancel));

    [Fact]
    public async Task AFileUnderARootNothingSaysWhereToFindHasNoTimeRead()
    {
        RecordingFileName name = Named();
        await File.WriteAllBytesAsync(Path.Combine(root, name.Value), new byte[188], Cancel);

        Assert.Null(await Weigher().LastWrittenAsync(new OutputRoot("bulk"), name, Cancel));
    }

    [Fact(DisplayName = "while a read of a disk is still out past its limit, a file under that disk is unanswered rather than not there, and its last write is unread")]
    public async Task WhileAReadIsStillOutAFileUnderThatDiskIsUnanswered()
    {
        RecordingFileName name = Named();
        await File.WriteAllBytesAsync(Path.Combine(root, name.Value), new byte[188], Cancel);
        HandTurnedClock clock = new();
        BoundedDiskReads reads = new(clock);
        using ManualResetEventSlim release = new();
        Task<BoundedRead<int>> stuck = reads.ReadAsync(new OutputRoot("primary"), () => Held(release), Cancel);
        await Eventually.Happens(() => clock.Pending is 1, "the read never began waiting for its limit");
        clock.Turn(BoundedDiskReads.Longest);
        await stuck;

        FileWeighing weighing = await Weigher(reads).WeighAsync(new OutputRoot("primary"), name, Cancel);
        DateTime? written = await Weigher(reads).LastWrittenAsync(new OutputRoot("primary"), name, Cancel);
        release.Set();

        Assert.True(weighing.IsUnanswered);
        Assert.Null(weighing.Bytes);
        Assert.Null(written);
    }

    [Fact(DisplayName = "a root nothing says where to find is asked of the driver once, and its file is weighed where the driver says it is")]
    public async Task ARootNothingSaysWhereToFindIsWeighedWhereTheDriverSaysItIs()
    {
        RecordingFileName name = Named();
        await File.WriteAllBytesAsync(Path.Combine(root, name.Value), new byte[188 * 2], Cancel);
        HeldOutputRootMounts mounts = new() { SecondLook = _ => OutputRootSecondLook.Seen(root) };

        FileWeighing weighing = await Weigher(mounts).WeighAsync(new OutputRoot("shelf-a-0a1b2c3d"), name, Cancel);

        Assert.Equal((376L, false), (weighing.Bytes, weighing.IsUnanswered));
        Assert.Equal([new OutputRoot("shelf-a-0a1b2c3d")], mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "a root the driver does not name, does not answer about or is not asked about holds no file that can be read: an answer, as before")]
    public async Task ARootTheDriverDoesNotPlaceHoldsNoFileThatCanBeRead()
    {
        HeldOutputRootMounts unseen = new() { SecondLook = _ => OutputRootSecondLook.Unseen };
        HeldOutputRootMounts unanswered = new() { SecondLook = _ => OutputRootSecondLook.Unanswered };
        HeldOutputRootMounts notAsked = new();

        FileWeighing notNamed = await Weigher(unseen).WeighAsync(new OutputRoot("shelf-a-0a1b2c3d"), Named(), Cancel);
        FileWeighing notAnswered = await Weigher(unanswered).WeighAsync(new OutputRoot("shelf-a-0a1b2c3d"), Named(), Cancel);
        FileWeighing asBefore = await Weigher(notAsked).WeighAsync(new OutputRoot("shelf-a-0a1b2c3d"), Named(), Cancel);

        Assert.Equal((null, false), (notNamed.Bytes, notNamed.IsUnanswered));
        Assert.Equal((null, false), (notAnswered.Bytes, notAnswered.IsUnanswered));
        Assert.Equal((null, false), (asBefore.Bytes, asBefore.IsUnanswered));
    }

    [Fact(DisplayName = "a file that is where the table says is weighed without the driver being asked, so a recording is weighed while the driver is stopped")]
    public async Task AFileThatIsWhereTheTableSaysIsWeighedWithoutAsking()
    {
        RecordingFileName name = Named();
        string path = Path.Combine(root, name.Value);
        DateTime written = new(2026, 8, 26, 20, 10, 0, 80, DateTimeKind.Utc);
        await File.WriteAllBytesAsync(path, new byte[188 * 2], Cancel);
        File.SetLastWriteTimeUtc(path, written);
        HeldOutputRootMounts mounts = new() { SecondLook = _ => throw new InvalidOperationException("Nothing here is looked at again.") };
        mounts.Hold(new StorageRootPath(ShelfA, root));

        FileWeighing weighing = await Weigher(mounts).WeighAsync(ShelfA, name, Cancel);

        Assert.Equal((376L, false), (weighing.Bytes, weighing.IsUnanswered));
        Assert.Equal(written, await Weigher(mounts).LastWrittenAsync(ShelfA, name, Cancel));
        Assert.Empty(mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "6: a file that is not where the table says is looked for where the driver now says the disk is, and weighed and timed there, before it is read as not there")]
    public async Task AFileOnADiskConnectedAgainUnderAnotherFolderIsWeighedWhereTheDriverNowSaysItIs()
    {
        RecordingFileName name = Named();
        string before = Directory.CreateDirectory(Path.Combine(root, "before")).FullName;
        string now = Directory.CreateDirectory(Path.Combine(root, "now")).FullName;
        string path = Path.Combine(now, name.Value);
        DateTime written = new(2026, 8, 26, 20, 10, 0, 80, DateTimeKind.Utc);
        await File.WriteAllBytesAsync(path, new byte[188 * 4], Cancel);
        File.SetLastWriteTimeUtc(path, written);
        HeldOutputRootMounts mounts = new() { SecondLook = _ => OutputRootSecondLook.Seen(now) };
        mounts.Hold(new StorageRootPath(ShelfA, before));

        FileWeighing weighing = await Weigher(mounts).WeighAsync(ShelfA, name, Cancel);
        DateTime? lastWritten = await Weigher(mounts).LastWrittenAsync(ShelfA, name, Cancel);

        Assert.Equal((752L, false), (weighing.Bytes, weighing.IsUnanswered));
        Assert.Equal(written, lastWritten);
        Assert.Equal([ShelfA, ShelfA], mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "6: a file missing where the table says, on a disk the driver still places in the same folder or in a folder that does not hold it either, is not there: an answer")]
    public async Task AFileMissingWhereTheDriverSaysTheDiskIsIsNotThere()
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName;
        HeldOutputRootMounts sameFolder = new() { SecondLook = _ => OutputRootSecondLook.Seen(root) };
        HeldOutputRootMounts anotherFolder = new() { SecondLook = _ => OutputRootSecondLook.Seen(elsewhere) };
        sameFolder.Hold(new StorageRootPath(ShelfA, root));
        anotherFolder.Hold(new StorageRootPath(ShelfA, root));

        FileWeighing whereItWas = await Weigher(sameFolder).WeighAsync(ShelfA, Named(), Cancel);
        FileWeighing whereItIsNow = await Weigher(anotherFolder).WeighAsync(ShelfA, Named(), Cancel);

        Assert.Equal((null, false), (whereItWas.Bytes, whereItWas.IsUnanswered));
        Assert.Equal((null, false), (whereItIsNow.Bytes, whereItIsNow.IsUnanswered));
        Assert.Equal([ShelfA], sameFolder.LookedAgainAt);
    }

    [Theory(DisplayName = "a file on a disk the driver sees and this process does not is unanswered rather than not there, whether or not the table already says where the disk is")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileOnADiskHiddenFromThisProcessIsUnanswered(bool inTheTable)
    {
        string hidden = Path.Combine(root, "shelf-a", "carina");
        HeldOutputRootMounts mounts = new() { SecondLook = _ => OutputRootSecondLook.Seen(hidden) };

        if (inTheTable)
        {
            mounts.Hold(new StorageRootPath(ShelfA, hidden));
        }

        FileWeighing weighing = await Weigher(mounts).WeighAsync(ShelfA, Named(), Cancel);
        DateTime? lastWritten = await Weigher(mounts).LastWrittenAsync(ShelfA, Named(), Cancel);

        Assert.True(weighing.IsUnanswered);
        Assert.Null(weighing.Bytes);
        Assert.Null(lastWritten);
    }

    [Fact(DisplayName = "6: a file missing where the table says, on a disk the driver does not answer about, is unanswered rather than not there, so nothing is concluded from a table that may be out of date")]
    public async Task AFileMissingOnADiskTheDriverDoesNotAnswerAboutIsUnanswered()
    {
        RecordingFileName name = Named();
        HeldOutputRootMounts mounts = new() { SecondLook = _ => OutputRootSecondLook.Unanswered };
        mounts.Hold(new StorageRootPath(ShelfA, root));

        FileWeighing weighing = await Weigher(mounts).WeighAsync(ShelfA, name, Cancel);
        DateTime? lastWritten = await Weigher(mounts).LastWrittenAsync(ShelfA, name, Cancel);

        Assert.True(weighing.IsUnanswered);
        Assert.Null(weighing.Bytes);
        Assert.Null(lastWritten);
    }

    [Fact(DisplayName = "6: a file missing where the table says, on a disk the driver no longer names, is not there, as a folder that is gone")]
    public async Task AFileMissingOnADiskTheDriverNoLongerNamesIsNotThere()
    {
        HeldOutputRootMounts mounts = new() { SecondLook = _ => OutputRootSecondLook.Unseen };
        mounts.Hold(new StorageRootPath(ShelfA, root));

        FileWeighing weighing = await Weigher(mounts).WeighAsync(ShelfA, Named(), Cancel);

        Assert.Equal((null, false), (weighing.Bytes, weighing.IsUnanswered));
    }

    [Fact(DisplayName = "where nobody is asked again, as for a root the setting names or with a driver from before disks were found, a file missing where it should be is not there, as before")]
    public async Task WhereNobodyIsAskedAgainAMissingFileIsNotThere()
    {
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(ShelfA, root));

        FileWeighing weighing = await Weigher(mounts).WeighAsync(ShelfA, Named(), Cancel);

        Assert.Equal((null, false), (weighing.Bytes, weighing.IsUnanswered));
    }

    [Fact(DisplayName = "a read still out past its limit is unanswered without the driver being asked where the disk is")]
    public async Task AReadStillOutIsUnansweredWithoutTheDriverBeingAsked()
    {
        RecordingFileName name = Named();
        HandTurnedClock clock = new();
        BoundedDiskReads reads = new(clock);
        using ManualResetEventSlim release = new();
        Task<BoundedRead<int>> stuck = reads.ReadAsync(ShelfA, () => Held(release), Cancel);
        await Eventually.Happens(() => clock.Pending is 1, "the read never began waiting for its limit");
        clock.Turn(BoundedDiskReads.Longest);
        await stuck;
        HeldOutputRootMounts mounts = new() { SecondLook = _ => throw new InvalidOperationException("Nothing here is looked at again.") };
        mounts.Hold(new StorageRootPath(ShelfA, root));

        FileWeighing weighing = await new LocalRecordingFileWeigher(mounts, reads, NullLogger<LocalRecordingFileWeigher>.Instance)
            .WeighAsync(ShelfA, name, Cancel);
        release.Set();

        Assert.True(weighing.IsUnanswered);
        Assert.Empty(mounts.LookedAgainAt);
    }

    private static LocalRecordingFileWeigher Weigher(HeldOutputRootMounts mounts)
        => new(mounts, new BoundedDiskReads(TimeProvider.System), NullLogger<LocalRecordingFileWeigher>.Instance);

    private static int Held(ManualResetEventSlim release)
    {
        release.Wait();

        return 0;
    }

    private static RecordingFileName Named() => RecordingFileName.For(RecordingId.New(), ".ts");

    private LocalRecordingFileWeigher Weigher() => Weigher(new BoundedDiskReads(TimeProvider.System));

    private LocalRecordingFileWeigher Weigher(BoundedDiskReads reads)
        => new(
            new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(new OutputRoot("primary"), root)] }),
            reads,
            NullLogger<LocalRecordingFileWeigher>.Instance);
}

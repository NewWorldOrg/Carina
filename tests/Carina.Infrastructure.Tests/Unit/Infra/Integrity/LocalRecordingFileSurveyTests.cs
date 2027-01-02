using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Integrity;

[Trait("Category", "Unit")]
public sealed class LocalRecordingFileSurveyTests
{
    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Bulk = new("bulk");

    private static readonly OutputRoot Shelf = new("shelf-a-0a1b2c3d");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    public static TheoryData<string> Awkward
    {
        get
        {
            var awkward = new TheoryData<string>();

            foreach (string name in AwkwardNames.All)
            {
                awkward.Add(name);
            }

            return awkward;
        }
    }

    [Fact]
    public async Task TheSurveyOffersTheRootsItWasToldAbout()
    {
        using var tree = new TempTree();
        LocalRecordingFileSurvey survey = Survey(new StorageRootPath(Primary, tree.Root));

        Assert.Equal(["primary"], (await survey.RootsAsync(Cancel)).Select(root => root.Value).ToArray());
    }

    [Fact]
    public async Task TheSurveyOffersNoRootWhenNothingIsMounted()
    {
        Assert.Empty(await Survey().RootsAsync(Cancel));
    }

    [Fact]
    public async Task AWalkReadsThePathAndTheSizeOfEveryFile()
    {
        using var tree = new TempTree();
        tree.Holding("one.m2ts", 100).Holding("two.m2ts", 3);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.True(listing.Reachable);
        Assert.Equal(100, listing.At("one.m2ts")?.SizeBytes);
        Assert.Equal(3, listing.At("two.m2ts")?.SizeBytes);
        Assert.Equal(2, listing.Files.Count);
    }

    [Fact]
    public async Task AWalkReadsAFileHoldingNothingAsHoldingNothing()
    {
        using var tree = new TempTree();
        tree.Holding("one.m2ts", 0);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.Equal(0, listing.At("one.m2ts")?.SizeBytes);
    }

    [Fact]
    public async Task AWalkOverAnEmptyRootComesBackReachableAndEmpty()
    {
        using var tree = new TempTree();

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.True(listing.Reachable);
        Assert.Empty(listing.Files);
    }

    [Fact]
    public async Task AWalkReachesIntoSubdirectoriesAndNamesWhatItFoundFromTheRootDown()
    {
        using var tree = new TempTree();
        tree.Holding("one.m2ts", 100).HoldingDirectory("thumbnails").Holding("thumbnails/one.jpg", 7);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.Equal(
            ["one.m2ts", "thumbnails/one.jpg"],
            listing.Files.Select(file => file.Path).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(7, listing.At("thumbnails/one.jpg")?.SizeBytes);
    }

    [Fact]
    public async Task AWalkReachesAllTheWayDownHoweverDeepItGoes()
    {
        using var tree = new TempTree();
        tree.HoldingDirectory("a/b/c").Holding("a/b/c/buried.m2ts", 9);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.Equal(["a/b/c/buried.m2ts"], listing.Files.Select(file => file.Path).ToArray());
    }

    [Fact]
    public async Task AWalkCountsDirectoriesAsNothingOfTheirOwn()
    {
        using var tree = new TempTree();
        tree.HoldingDirectory("empty-one").HoldingDirectory("empty-two");

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.True(listing.Reachable);
        Assert.Empty(listing.Files);
    }

    [Fact]
    public async Task AWalkDoesNotFollowALinkOutOfTheRoot()
    {
        using var tree = new TempTree();
        using var elsewhere = new TempTree();
        elsewhere.Holding("outside.m2ts", 11);
        tree.Holding("one.m2ts", 100);
        Directory.CreateSymbolicLink(tree.Under("away"), elsewhere.Root);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.Equal(["one.m2ts"], listing.Files.Select(file => file.Path).ToArray());
    }

    [Fact]
    public async Task ARootNobodyMountedIsOutOfReachRatherThanEmpty()
    {
        using var tree = new TempTree();

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Bulk, Cancel);

        Assert.False(listing.Reachable);
        Assert.Equal("bulk", listing.Root.Value);
    }

    [Fact]
    public async Task ARootMountedWhereThereIsNoDirectoryIsOutOfReachRatherThanEmpty()
    {
        using var tree = new TempTree();

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Under("gone")))
            .ListAsync(Primary, Cancel);

        Assert.False(listing.Reachable);
    }

    [Fact]
    public async Task AWalkOfNoRootAtAllIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Survey().ListAsync(null!, Cancel));
    }

    [Fact]
    public async Task AWalkThatWasCalledOffIsNotWalked()
    {
        using var tree = new TempTree();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, cancelled.Token));
    }

    [Theory]
    [MemberData(nameof(Awkward))]
    public async Task ANameTheDiskAllowsIsReadAndCarriedAsItIs(string name)
    {
        using var tree = new TempTree();
        tree.Holding(name, 12);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.True(listing.Reachable);
        Assert.Equal([name], listing.Files.Select(file => file.Path).ToArray());
        Assert.Equal(12, listing.At(name)?.SizeBytes);
    }

    [Fact]
    public async Task APathFarLongerThanAnyLedgerNameIsRead()
    {
        using var tree = new TempTree();
        string deep = string.Join("/", Enumerable.Repeat(new string('a', 200), 6));
        tree.Holding(deep, 3);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.Equal([deep], listing.Files.Select(file => file.Path).ToArray());
        Assert.True(deep.Length > 1024);
    }

    [Fact]
    public async Task ABackslashInANameIsNotADirectorySeparator()
    {
        using var tree = new TempTree();
        tree.Holding("a\\b.m2ts", 1).Holding("a/b.m2ts", 2);

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.Equal(
            ["a/b.m2ts", "a\\b.m2ts"],
            listing.Files.Select(file => file.Path).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(1, listing.At("a\\b.m2ts")?.SizeBytes);
        Assert.Equal(2, listing.At("a/b.m2ts")?.SizeBytes);
    }

    [Fact]
    public void AWalkReachesIntoSubdirectories()
    {
        Assert.True(LocalRecordingFileSurvey.HowItWalks.RecurseSubdirectories);
    }

    [Fact]
    public void AWalkRefusesToPassOverWhatItCannotRead()
    {
        Assert.False(LocalRecordingFileSurvey.HowItWalks.IgnoreInaccessible);
    }

    [Fact]
    public void AWalkStepsOverLinksAndNothingElse()
    {
        Assert.Equal(FileAttributes.ReparsePoint, LocalRecordingFileSurvey.HowItWalks.AttributesToSkip);
    }

    [Theory(DisplayName = "a found disk the driver does not name, or does not answer for, is out of reach: nothing under the folder the table still holds for it is listed, whatever is there now")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFoundDiskTheDriverDoesNotVouchForIsOutOfReach(bool answered)
    {
        using var disks = new TempTree();
        disks.Holding("shelf-a/carina/another-disks.ts", 7);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = _ => answered ? OutputRootSecondLook.Unseen : OutputRootSecondLook.Unanswered;

        RootListing listing = await Survey(mounts).ListAsync(Shelf, Cancel);

        Assert.False(listing.Reachable);
        Assert.Empty(listing.Files);
        Assert.Equal([Shelf], mounts.LookedAgainAt);
    }

    [Fact(DisplayName = "a found disk the driver now names in another folder is walked there, not where the table had it")]
    public async Task AFoundDiskIsWalkedWhereTheDriverNowNamesIt()
    {
        using var disks = new TempTree();
        disks.Holding("shelf-a/carina/another-disks.ts", 7).Holding("shelf-b/carina/one.ts", 100);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(disks.Under("shelf-b", "carina"));

        RootListing listing = await Survey(mounts).ListAsync(Shelf, Cancel);

        Assert.True(listing.Reachable);
        Assert.Equal(["one.ts"], listing.Files.Select(file => file.Path));
    }

    [Fact(DisplayName = "a found disk whose folder is gone is out of reach even when the driver still names it there")]
    public async Task AFoundDiskWhoseFolderIsGoneIsOutOfReach()
    {
        using var disks = new TempTree();
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Shelf, disks.Under("shelf-a", "carina")));
        mounts.SecondLook = _ => OutputRootSecondLook.Seen(disks.Under("shelf-a", "carina"));

        RootListing listing = await Survey(mounts).ListAsync(Shelf, Cancel);

        Assert.False(listing.Reachable);
    }

    [Fact(DisplayName = "a root nobody is asked about, a configured one or any root beside an older driver, is walked where it is held to be, and a name nothing places is out of reach")]
    public async Task ARootNobodyIsAskedAboutIsWalkedWhereItIsHeldToBe()
    {
        using var tree = new TempTree();
        tree.Holding("one.ts", 100);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Primary, tree.Root));
        LocalRecordingFileSurvey survey = Survey(mounts);

        RootListing held = await survey.ListAsync(Primary, Cancel);
        RootListing unplaced = await survey.ListAsync(Bulk, Cancel);

        Assert.True(held.Reachable);
        Assert.Equal(["one.ts"], held.Files.Select(file => file.Path));
        Assert.False(unplaced.Reachable);
    }

    [Fact(DisplayName = "a disk that does not answer is out of reach within the time one reading of a disk is given, and the other disks are walked as before")]
    public async Task ADiskThatDoesNotAnswerIsOutOfReach()
    {
        using var silentDisk = new TempTree();
        using var other = new TempTree();
        silentDisk.Holding("one.ts", 100);
        other.Holding("two.ts", 100);
        HeldOutputRootMounts mounts = new();
        mounts.Hold(new StorageRootPath(Primary, silentDisk.Root), new StorageRootPath(Bulk, other.Root));
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Primary);
        LocalRecordingFileSurvey survey = Survey(mounts, silent.Reads);

        RootListing unanswered = await survey.ListAsync(Primary, Cancel);
        RootListing walked = await survey.ListAsync(Bulk, Cancel);

        Assert.False(unanswered.Reachable);
        Assert.Empty(unanswered.Files);
        Assert.True(walked.Reachable);
        Assert.Equal(["two.ts"], walked.Files.Select(file => file.Path));
    }

    [Fact(DisplayName = "a disk that holds more files than one reading takes is walked to its end, and every file is listed once")]
    public async Task ADiskThatHoldsMoreFilesThanOneReadingTakesIsWalkedToItsEnd()
    {
        using var tree = new TempTree();
        string[] held =
        [
            .. Enumerable.Range(0, LocalRecordingFileSurvey.FilesReadAtOnce + 1).Select(place => $"{place:D4}.ts"),
            .. Enumerable.Range(0, LocalRecordingFileSurvey.FilesReadAtOnce).Select(place => $"below/{place:D4}.ts"),
        ];

        foreach (string file in held)
        {
            tree.Holding(file, 1);
        }

        RootListing listing = await Survey(new StorageRootPath(Primary, tree.Root)).ListAsync(Primary, Cancel);

        Assert.True(listing.Reachable);
        Assert.Equal(held.Order(StringComparer.Ordinal), listing.Files.Select(file => file.Path).Order(StringComparer.Ordinal));
    }

    private static LocalRecordingFileSurvey Survey(IOutputRootMounts mounts, BoundedDiskReads? reads = null)
        => new(mounts, reads ?? new BoundedDiskReads(TimeProvider.System), NullLogger<LocalRecordingFileSurvey>.Instance);

    private static LocalRecordingFileSurvey Survey(params StorageRootPath[] mounted)
        => new(
            new OutputRootMounts(new IntegritySettings { OutputRoots = mounted }),
            new BoundedDiskReads(TimeProvider.System),
            NullLogger<LocalRecordingFileSurvey>.Instance);
}

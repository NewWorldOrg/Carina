using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class OutputRootMountsTests
{
    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Bulk = new("bulk");

    [Fact(DisplayName = "a root the setting names is where the setting says it is mounted")]
    public void ARootTheSettingNamesIsWhereTheSettingSays()
    {
        OutputRootMounts mounts = Written("primary=/srv/recordings;bulk=/mnt/bulk");

        Assert.Equal("/srv/recordings", mounts.WhereIs(Primary));
        Assert.Equal("/mnt/bulk", mounts.WhereIs(Bulk));
    }

    [Fact(DisplayName = "a root the setting does not name is nowhere")]
    public void ARootTheSettingDoesNotNameIsNowhere()
    {
        Assert.Null(Written("primary=/srv/recordings").WhereIs(Bulk));
    }

    [Fact(DisplayName = "a root is found by its name as written, capitals and all")]
    public void ARootIsFoundByItsNameAsWritten()
    {
        OutputRootMounts mounts = Written("Primary=/srv/recordings");

        Assert.Null(mounts.WhereIs(Primary));
        Assert.Equal("/srv/recordings", mounts.WhereIs(new OutputRoot("Primary")));
    }

    [Fact(DisplayName = "every root is listed with its path, in the order the setting wrote them")]
    public void EveryRootIsListedInTheOrderWritten()
    {
        OutputRootMounts mounts = Written("primary=/srv/recordings;bulk=/mnt/bulk");

        Assert.Equal(
            [(Primary, "/srv/recordings"), (Bulk, "/mnt/bulk")],
            mounts.All().Select(mounted => (mounted.Root, mounted.Path)));
    }

    [Theory(DisplayName = "a setting that names no root lists nothing and finds nothing")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(";")]
    [InlineData(" ; ;; ")]
    public void ASettingThatNamesNoRootListsNothing(string? written)
    {
        OutputRootMounts mounts = Written(written);

        Assert.Empty(mounts.All());
        Assert.Null(mounts.WhereIs(Primary));
    }

    [Fact(DisplayName = "separators with nothing between them and spaces around a name or a path are passed over")]
    public void StraySeparatorsAndSpacesArePassedOver()
    {
        OutputRootMounts mounts = Written(";; primary = /srv/recordings ;;  bulk=/mnt/bulk ; ");

        Assert.Equal(
            [(Primary, "/srv/recordings"), (Bulk, "/mnt/bulk")],
            mounts.All().Select(mounted => (mounted.Root, mounted.Path)));
    }

    [Fact(DisplayName = "a path is everything after the first equals sign")]
    public void APathIsEverythingAfterTheFirstEqualsSign()
    {
        Assert.Equal("/srv/a=b", Written("primary=/srv/a=b").WhereIs(Primary));
    }

    [Fact(DisplayName = "two names at one path are both kept and both answer with it")]
    public void TwoNamesAtOnePathAreBothKept()
    {
        OutputRootMounts mounts = Written("primary=/srv/one;bulk=/srv/one");

        Assert.Equal(2, mounts.All().Count);
        Assert.Equal(("/srv/one", "/srv/one"), (mounts.WhereIs(Primary), mounts.WhereIs(Bulk)));
    }

    [Fact(DisplayName = "a name written twice is refused, naming the setting and the root")]
    public void ANameWrittenTwiceIsRefused()
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => Written("primary=/srv/one;primary=/srv/two"));

        Assert.Contains("Integrity:OutputRoots mounts 'primary' twice", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a name written twice with the same path is refused all the same")]
    public void ANameWrittenTwiceWithTheSamePathIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Written("primary=/srv/one;primary=/srv/one"));
    }

    [Theory(DisplayName = "an entry that is no name=/path is refused, naming the setting")]
    [InlineData("primary")]
    [InlineData("primary=")]
    [InlineData("=/srv/recordings")]
    [InlineData("primary=srv/recordings")]
    [InlineData("../etc=/srv/recordings")]
    [InlineData("primary=/srv/recordings;bulk")]
    public void AnEntryThatIsNoNameAndPathIsRefused(string written)
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => Written(written));

        Assert.Contains("Integrity:OutputRoots", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a list handed over that holds one name twice answers with the first and lists both")]
    public void AListThatHoldsOneNameTwiceAnswersWithTheFirst()
    {
        OutputRootMounts mounts = new(new IntegritySettings
        {
            OutputRoots = [new StorageRootPath(Primary, "/srv/one"), new StorageRootPath(Primary, "/srv/two")],
        });

        Assert.Equal("/srv/one", mounts.WhereIs(Primary));
        Assert.Equal(["/srv/one", "/srv/two"], mounts.All().Select(mounted => mounted.Path));
    }

    [Fact(DisplayName = "with no found disks handed in, looking again asks nobody and answers with what the setting says")]
    public async Task WithNoFoundDisksLookingAgainAsksNobody()
    {
        OutputRootMounts mounts = Written("primary=/srv/recordings");

        OutputRootSecondLook configured = await mounts.LookAgainAsync(Primary, CancellationToken.None);
        OutputRootSecondLook unknown = await mounts.LookAgainAsync(Bulk, CancellationToken.None);

        Assert.Equal((SecondLookStanding.NotAsked, "/srv/recordings"), (configured.Standing, configured.Path));
        Assert.Equal((SecondLookStanding.NotAsked, null), (unknown.Standing, unknown.Path));
    }

    [Fact(DisplayName = "a found disk is listed after the roots the setting names and answers with its room under the folder of disks")]
    public async Task AFoundDiskIsListedAfterTheRootsTheSettingNames()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("shelf-a-0a1b2c3d", "shelf-a"), RecordingDiskShelf.Row("gone-11223344", null));
        OutputRootMounts mounts = await WithFoundDisksAsync(shelf, new ScriptedDriverClient());

        Assert.Equal(
            [("primary", "/srv/made-up/primary"), ("shelf-a-0a1b2c3d", "/srv/made-up/disks/shelf-a/carina")],
            mounts.All().Select(mounted => (mounted.Root.Value, mounted.Path)));
        Assert.Equal("/srv/made-up/disks/shelf-a/carina", mounts.WhereIs(new OutputRoot("shelf-a-0a1b2c3d")));
        Assert.Null(mounts.WhereIs(new OutputRoot("gone-11223344")));
    }

    [Fact(DisplayName = "a root the setting names keeps the path the setting gives, whatever row carries its name, and looking again at it asks nobody")]
    public async Task ARootTheSettingNamesKeepsThePathTheSettingGives()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("primary", "shelf-a", inUse: true));
        ScriptedDriverClient driver = new();
        OutputRootMounts mounts = await WithFoundDisksAsync(shelf, driver);

        OutputRootSecondLook look = await mounts.LookAgainAsync(Primary, CancellationToken.None);

        Assert.Equal("/srv/made-up/primary", mounts.WhereIs(Primary));
        Assert.Equal(["/srv/made-up/primary"], mounts.All().Select(mounted => mounted.Path));
        Assert.Equal((SecondLookStanding.NotAsked, "/srv/made-up/primary"), (look.Standing, look.Path));
        Assert.Equal(0, driver.StorageReads);
    }

    [Fact(DisplayName = "looking again at a name the setting does not give asks the driver, and the name is then found")]
    public async Task LookingAgainAtANameTheSettingDoesNotGiveAsksTheDriver()
    {
        await using RecordingDiskShelf shelf = new();
        ScriptedDriverClient driver = new()
        {
            StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached(
                [RecordingDiskShelf.Configured("primary"), RecordingDiskShelf.Found("shelf-a-0a1b2c3d", "shelf-a")]),
        };
        OutputRootMounts mounts = await WithFoundDisksAsync(shelf, driver);
        bool nowhereBefore = mounts.WhereIs(new OutputRoot("shelf-a-0a1b2c3d")) is null;

        OutputRootSecondLook look = await mounts.LookAgainAsync(new OutputRoot("shelf-a-0a1b2c3d"), CancellationToken.None);

        Assert.True(nowhereBefore);
        Assert.Equal((SecondLookStanding.Seen, "/srv/made-up/disks/shelf-a/carina"), (look.Standing, look.Path));
        Assert.Equal("/srv/made-up/disks/shelf-a/carina", mounts.WhereIs(new OutputRoot("shelf-a-0a1b2c3d")));
        Assert.Equal(1, driver.StorageReads);
    }

    [Fact(DisplayName = "settings that mount nothing list nothing")]
    public void SettingsThatMountNothingListNothing()
    {
        OutputRootMounts mounts = new(new IntegritySettings());

        Assert.Empty(mounts.All());
        Assert.Null(mounts.WhereIs(Primary));
    }

    [Fact(DisplayName = "a found disk whose row carries the name of another place of this process is no mount of the recordings, so that place keeps its name to itself")]
    public async Task AFoundDiskUnderAnotherPlacesNameIsNoMount()
    {
        await using RecordingDiskShelf shelf = new();
        shelf.Table.Hold(RecordingDiskShelf.Row("thumbnails", "shelf-a", inUse: true), RecordingDiskShelf.Row("Primary", "shelf-b"));
        ScriptedDriverClient driver = new();
        OutputRootMounts mounts = await WithFoundDisksAsync(
            shelf,
            driver,
            new ReservedDiskNames([Primary], [new OutputRoot("thumbnails")]));

        OutputRootSecondLook look = await mounts.LookAgainAsync(new OutputRoot("thumbnails"), CancellationToken.None);

        Assert.Equal(["primary"], mounts.All().Select(mounted => mounted.Root.Value));
        Assert.Null(mounts.WhereIs(new OutputRoot("thumbnails")));
        Assert.Null(mounts.WhereIs(new OutputRoot("Primary")));
        Assert.Equal((SecondLookStanding.NotAsked, null), (look.Standing, look.Path));
        Assert.Equal(0, driver.StorageReads);
    }

    [Fact]
    public void TheMountsAreAskedForSomethingRatherThanNothing()
    {
        Assert.Throws<ArgumentNullException>(() => new OutputRootMounts(null!));
        Assert.Throws<ArgumentNullException>(() => Written("primary=/srv/recordings").WhereIs(null!));
    }

    private static Task<OutputRootMounts> WithFoundDisksAsync(RecordingDiskShelf shelf, ScriptedDriverClient driver)
        => WithFoundDisksAsync(shelf, driver, RecordingDiskShelf.Reserving("primary"));

    private static async Task<OutputRootMounts> WithFoundDisksAsync(
        RecordingDiskShelf shelf,
        ScriptedDriverClient driver,
        ReservedDiskNames reserved)
    {
        KnownRecordingDisks disks = shelf.Keeper(reserved);
        await disks.StartAsync(CancellationToken.None);

        return new OutputRootMounts(
            new IntegritySettings
            {
                OutputRoots = [new StorageRootPath(Primary, "/srv/made-up/primary")],
            },
            new FoundDiskMounts(
                disks,
                reserved,
                RecordingSettings.Default with { DisksFolder = RecordingDiskShelf.DisksFolder },
                driver,
                new HeldDriverObservation
                {
                    Current = DriverObservation.Of(
                        FakeDriver.HelloFor("instance-a", capabilities: [DriverCapabilities.RecordingDisks]),
                        []),
                },
                shelf.Clock));
    }

    private static OutputRootMounts Written(string? written)
        => new(new IntegrityOptions { OutputRoots = written }.Read());
}

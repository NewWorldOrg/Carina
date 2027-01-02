using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Recordings;

[Trait("Category", "Unit")]
public sealed class DisksInUseTests
{
    private static readonly DateTime Changed = new(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Configured = new("primary");

    [Fact(DisplayName = "with no row at all, the one root the settings name is the one in use, as before there was a table")]
    public void WithNoRowTheConfiguredRootIsTheOneInUse()
    {
        DisksInUse disks = DisksInUse.Of([], Configured);

        Assert.Equal(["primary"], Names(disks));
        Assert.Null(disks.Fixed);
        Assert.Equal(Configured, disks.Configured);
    }

    [Fact(DisplayName = "a disk switched on is in use beside the configured root, and one switched off is not")]
    public void ADiskSwitchedOnIsInUseBesideTheConfiguredRoot()
    {
        DisksInUse disks = DisksInUse.Of(
            [Row("disk-b-0000000b", inUse: true), Row("disk-c-0000000c", inUse: false)],
            Configured);

        Assert.Equal(["disk-b-0000000b", "primary"], Names(disks));
    }

    [Fact(DisplayName = "the configured root is not in use once its own row says it is switched off")]
    public void TheConfiguredRootIsNotInUseOnceItsRowIsSwitchedOff()
    {
        DisksInUse disks = DisksInUse.Of(
            [Row("primary", inUse: false), Row("disk-b-0000000b", inUse: true)],
            Configured);

        Assert.Equal(["disk-b-0000000b"], Names(disks));
    }

    [Fact(DisplayName = "the configured root whose row is switched on is counted once")]
    public void TheConfiguredRootWithARowIsCountedOnce()
        => Assert.Equal(["primary"], Names(DisksInUse.Of([Row("primary", inUse: true)], Configured)));

    [Fact(DisplayName = "every disk switched off leaves nothing in use, the configured root included")]
    public void EveryDiskSwitchedOffLeavesNothingInUse()
        => Assert.Empty(DisksInUse.Of([Row("primary", inUse: false)], Configured).Roots);

    [Fact(DisplayName = "the disk new recordings are fixed to is carried with the disks in use")]
    public void TheFixedDiskIsCarried()
    {
        DisksInUse disks = DisksInUse.Of(
            [Row("disk-b-0000000b", inUse: true, isFixed: true), Row("disk-c-0000000c", inUse: true)],
            Configured);

        Assert.Equal(new OutputRoot("disk-b-0000000b"), disks.Fixed);
    }

    [Fact(DisplayName = "with a driver that does not choose disks, only the configured root is in use whatever the rows say, and nothing is fixed")]
    public void OnlyTheConfiguredRootIsInUseWithADriverThatDoesNotChooseDisks()
    {
        DisksInUse disks = DisksInUse.OnlyTheConfigured(Configured);

        Assert.Equal(["primary"], Names(disks));
        Assert.Null(disks.Fixed);
    }

    private static string[] Names(DisksInUse disks) => [.. disks.Roots.Select(root => root.Value)];

    private static RecordingDisk Row(string name, bool inUse, bool isFixed = false)
        => RecordingDisk.Rehydrate(new OutputRoot(name), null, inUse, isFixed, Changed);
}

using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Recordings;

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

    [Fact(DisplayName = "settings that mount nothing list nothing")]
    public void SettingsThatMountNothingListNothing()
    {
        OutputRootMounts mounts = new(new IntegritySettings());

        Assert.Empty(mounts.All());
        Assert.Null(mounts.WhereIs(Primary));
    }

    [Fact]
    public void TheMountsAreAskedForSomethingRatherThanNothing()
    {
        Assert.Throws<ArgumentNullException>(() => new OutputRootMounts(null!));
        Assert.Throws<ArgumentNullException>(() => Written("primary=/srv/recordings").WhereIs(null!));
    }

    private static OutputRootMounts Written(string? written)
        => new(new IntegrityOptions { OutputRoots = written }.Read());
}

using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class OutputRootDeclarationsTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly StorageRootDto Primary = new() { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true };

    [Fact(DisplayName = "the roots this process holds are declared after the driver's, measured on this machine")]
    public async Task TheRootsThisProcessHoldsAreDeclaredAfterTheDriversMeasuredOnThisMachine()
    {
        using var shelf = new TempTree();
        OutputRootDeclarations declarations = Declaring([Primary], shelf.Root, new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance));

        DriverCall<IReadOnlyList<StorageRootDto>> answer = await declarations.ReadAsync(Cancel);

        Assert.True(answer.TryGetValue(out IReadOnlyList<StorageRootDto>? declared));
        Assert.Equal(["primary", "encodes"], declared.Select(root => root.Name));
        Assert.True(declared[1].Writable);
        Assert.True(declared[1].TotalBytes > 0);
        Assert.True(declared[1].FreeBytes > 0);
        Assert.True(declared[1].FreeBytes <= declared[1].TotalBytes);
        Assert.Empty(shelf.Snapshot());
    }

    [Fact(DisplayName = "a held root a rename does not land in is declared as not writable")]
    public async Task AHeldRootARenameDoesNotLandInIsDeclaredAsNotWritable()
    {
        using var shelf = new TempTree();
        OutputRootDeclarations declarations = Declaring(
            [Primary],
            shelf.Root,
            new ScriptedProbe(new RenameVerdict(RenameStanding.CannotWriteTo, "Read-only file system")));

        DriverCall<IReadOnlyList<StorageRootDto>> answer = await declarations.ReadAsync(Cancel);

        Assert.True(answer.TryGetValue(out IReadOnlyList<StorageRootDto>? declared));
        Assert.False(declared[1].Writable);
        Assert.True(declared[1].TotalBytes > 0);
    }

    [Fact]
    public async Task AHeldRootThatIsNotThereIsDeclaredUnmeasured()
    {
        using var shelf = new TempTree();
        OutputRootDeclarations declarations = Declaring([Primary], shelf.Under("nowhere"), new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance));

        DriverCall<IReadOnlyList<StorageRootDto>> answer = await declarations.ReadAsync(Cancel);

        Assert.True(answer.TryGetValue(out IReadOnlyList<StorageRootDto>? declared));
        Assert.Equal(0, declared[1].TotalBytes);
        Assert.False(declared[1].Writable);
    }

    [Fact(DisplayName = "a held root named like one the driver declares is left out, and the warning names it")]
    public async Task AHeldRootNamedLikeOneTheDriverDeclaresIsLeftOut()
    {
        using var shelf = new TempTree();
        var log = new HeardOf<OutputRootDeclarations>();
        OutputRootDeclarations declarations = Declaring([Primary], shelf.Root, new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance), "primary", log);

        DriverCall<IReadOnlyList<StorageRootDto>> answer = await declarations.ReadAsync(Cancel);

        Assert.True(answer.TryGetValue(out IReadOnlyList<StorageRootDto>? declared));
        Assert.Equal(Primary, Assert.Single(declared));
        string warning = Assert.Single(log.Warnings);
        Assert.Contains("primary", warning, StringComparison.Ordinal);
        Assert.Contains("left out", warning, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a held root named like one the driver declares is warned about the first time the set is read, and only at debug each time after that while nothing changes")]
    public async Task AHeldRootNamedLikeOneTheDriverDeclaresIsWarnedAboutOnce()
    {
        using var shelf = new TempTree();
        var log = new HeardOf<OutputRootDeclarations>();
        OutputRootDeclarations declarations = Declaring([Primary], shelf.Root, new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance), "primary", log);

        await declarations.ReadAsync(Cancel);
        await declarations.ReadAsync(Cancel);
        await declarations.ReadAsync(Cancel);

        WrittenLine[] shadowed = [.. log.Saying("has the name of a root the driver declares")];
        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Debug], shadowed.Select(line => line.Level));
        Assert.All(shadowed, line => Assert.Equal("primary", line.Value("Root")));
    }

    [Fact(DisplayName = "once the driver stops declaring the name a held root shares, that is said once, and a set that never clashed says nothing")]
    public async Task ARootThatIsNoLongerShadowedIsSaidOnce()
    {
        using var shelf = new TempTree();
        var log = new HeardOf<OutputRootDeclarations>();
        var driver = new ScriptedDriverClient { StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached([Primary]) };
        var clock = new HandTurnedClock(new DateTimeOffset(2026, 9, 5, 4, 0, 0, TimeSpan.Zero));
        var declarations = new OutputRootDeclarations(
            new StorageMonitor(driver, clock, StorageMonitorSettings.Default),
            new EncodeSettings { OutputRoots = [new StorageRootPath(new OutputRoot("primary"), shelf.Root)] },
            new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance),
            log);
        var quiet = new HeardOf<OutputRootDeclarations>();
        OutputRootDeclarations neverClashed = Declaring([Primary], shelf.Root, new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance), "encodes", quiet);

        await declarations.ReadAsync(Cancel);
        driver.StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached([]);
        clock.Turn(StorageMonitorSettings.Default.RestBetweenReads);
        await declarations.ReadAsync(Cancel);
        clock.Turn(StorageMonitorSettings.Default.RestBetweenReads);
        await declarations.ReadAsync(Cancel);
        await neverClashed.ReadAsync(Cancel);
        await neverClashed.ReadAsync(Cancel);

        WrittenLine over = Assert.Single(log.Saying("any more"));
        Assert.Equal(LogLevel.Information, over.Level);
        Assert.DoesNotContain(quiet.Lines, line => line.Level >= LogLevel.Information);
    }

    [Fact(DisplayName = "a driver that cannot be reached leaves the set unanswered rather than answered with half of it")]
    public async Task ADriverThatCannotBeReachedLeavesTheSetUnanswered()
    {
        using var shelf = new TempTree();
        var driver = new ScriptedDriverClient
        {
            StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("no socket at that path"),
        };
        OutputRootDeclarations declarations = Declaring(driver, shelf.Root, new DirectoryRenameProbe(NullLogger<DirectoryRenameProbe>.Instance), "encodes", new HeardOf<OutputRootDeclarations>());

        DriverCall<IReadOnlyList<StorageRootDto>> answer = await declarations.ReadAsync(Cancel);

        Assert.Equal(DriverCallOutcome.Unreachable, answer.Outcome);
        Assert.Equal("no socket at that path", answer.Failure);
    }

    private static OutputRootDeclarations Declaring(
        IReadOnlyList<StorageRootDto> driverDeclares,
        string shelf,
        IRenameProbe probe,
        string held = "encodes",
        HeardOf<OutputRootDeclarations>? log = null)
        => Declaring(
            new ScriptedDriverClient { StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Reached(driverDeclares) },
            shelf,
            probe,
            held,
            log ?? new HeardOf<OutputRootDeclarations>());

    private static OutputRootDeclarations Declaring(
        ScriptedDriverClient driver,
        string shelf,
        IRenameProbe probe,
        string held,
        HeardOf<OutputRootDeclarations> log)
        => new(
            new StorageMonitor(driver, TimeProvider.System, StorageMonitorSettings.Default),
            new EncodeSettings { OutputRoots = [new StorageRootPath(new OutputRoot(held), shelf)] },
            probe,
            log);
}

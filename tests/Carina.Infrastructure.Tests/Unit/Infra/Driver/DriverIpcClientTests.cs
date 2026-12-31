extern alias driver;

using System.Net.Sockets;
using System.Runtime.Versioning;

using Carina.Domain.Driver;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Driver;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using driver::Puppis.Driver.Sessions;
using driver::Puppis.Driver.Tuning.Dvb;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Driver;

[Trait("Category", "Unit")]
public sealed class DriverIpcClientTests
{
    private static string NewSocketPath()
        => Path.Combine(
            Directory.CreateTempSubdirectory("carina-ipc-").FullName,
            "driver.sock");

    private static DriverIpcClient ClientFor(string socketPath)
        => ClientFor(socketPath, NullLogger<DriverIpcClient>.Instance);

    private static DriverIpcClient ClientFor(string socketPath, ILogger<DriverIpcClient> logger)
        => ClientFor(socketPath, logger, new HeardDiskAnswers());

    private static DriverIpcClient ClientFor(string socketPath, ILogger<DriverIpcClient> logger, HeardDiskAnswers heard)
        => new(Options.Create(new DriverOptions { SocketPath = socketPath }), logger, heard);

    private static string[] TunerKeepingCapabilities =>
    [
        DriverCapabilities.Recording,
        DriverCapabilities.Live,
        DriverCapabilities.DeviceDetection,
        DriverCapabilities.TunerLedger,
        DriverCapabilities.LiveTunerToggle,
        DriverCapabilities.TypedTuning,
        DriverCapabilities.LnbPowerSwitch,
    ];

    [Fact]
    public async Task ReadsTheDriversHello()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out DriverHello? hello));
        Assert.Equal(DriverProtocol.Version, hello.ProtocolVersion);
        Assert.Equal("instance-a", hello.InstanceId);
        Assert.Equal(["recording", "live"], hello.Capabilities);
    }

    [Fact]
    public async Task ARefusalSurfacesTheProblemInsteadOfThrowing()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.RefuseEverythingWith = new DriverProblem("draining", ["The driver is shutting down."]);
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("draining", call.Problem?.Title);
    }

    [Fact]
    public async Task AMissingSocketIsUnreachableNotAnException()
    {
        using DriverIpcClient client = ClientFor(NewSocketPath());

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.NotNull(call.Failure);
    }

    [Fact]
    public async Task AStaleSocketFileIsUnreachableNotAnException()
    {
        string socketPath = NewSocketPath();
        await File.WriteAllTextAsync(socketPath, string.Empty, CancellationToken.None);
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
    }

    [Fact]
    public async Task ATruncatedBodyReadsAsUnreachableNotAsAnAnswer()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.TruncateHealth = true;
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
    }

    [Fact]
    public async Task ReadsTheActiveSessions()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.Sessions =
        [
            new SessionSnapshot(
                SessionId.Parse("rec-1"),
                SessionPurpose.Recording,
                "fake-terrestrial",
                SessionState.Active,
                DateTimeOffset.UtcNow),
            new SessionSnapshot(
                SessionId.Parse("rec-2"),
                SessionPurpose.Recording,
                "fake-satellite",
                SessionState.Stopping,
                DateTimeOffset.UtcNow),
        ];
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<IReadOnlyList<SessionSnapshot>> call = await client.GetActiveSessionsAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out IReadOnlyList<SessionSnapshot>? sessions));
        Assert.Equal(2, sessions.Count);
        Assert.Equal("rec-1", sessions[0].SessionId.Value);
        Assert.Equal(SessionState.Stopping, sessions[1].State);
    }

    [Fact]
    public async Task ReadsTheDiagnostics()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.Diagnostics =
        [
            new DiagnosticSnapshot(
                DiagnosticReason.RecordingWriteFailed,
                DateTimeOffset.UtcNow,
                "fake-terrestrial",
                SessionId.Parse("rec-1"),
                "No space left on device"),
        ];
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<IReadOnlyList<DiagnosticSnapshot>> call = await client.GetDiagnosticsAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out IReadOnlyList<DiagnosticSnapshot>? diagnostics));
        DiagnosticSnapshot entry = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticReason.RecordingWriteFailed, entry.Reason);
        Assert.Equal("rec-1", entry.SessionId.Value);
    }

    [Fact]
    public async Task ReadsTheDetectedDevices()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.DetectedDevices =
        [
            new DetectedDeviceDto
            {
                DeviceId = "adapter0",
                Detection = DeviceDetection.Detected,
                Kinds = [TunerKind.Terrestrial],
            },
            new DetectedDeviceDto
            {
                DeviceId = "adapter1",
                Detection = DeviceDetection.Busy,
                Detail = "held by another process",
            },
        ];
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<IReadOnlyList<DetectedDeviceDto>> call = await client.GetDetectedDevicesAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out IReadOnlyList<DetectedDeviceDto>? devices));
        Assert.Equal(2, devices.Count);
        Assert.Equal("adapter0", devices[0].DeviceId);
        Assert.Equal([TunerKind.Terrestrial], devices[0].Kinds);
        Assert.Equal(DeviceDetection.Busy, devices[1].Detection);
    }

    [Fact(DisplayName = "reads the disks the driver found, with the name of each one that carries a mark")]
    public async Task ReadsTheDisksTheDriverFound()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: [DriverCapabilities.RecordingDisks]));
        driver.Disks =
        [
            new StorageDiskDto { Folder = "shelf-a", Filesystem = "ext4", FreeBytes = 40, TotalBytes = 100, Name = "shelf-a-0a1b2c3d" },
            new StorageDiskDto { Folder = "shelf-b", FreeBytes = 0, TotalBytes = 0, Problem = DiskProblems.Unmeasured },
        ];
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<IReadOnlyList<StorageDiskDto>> call = await client.GetDisksAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out IReadOnlyList<StorageDiskDto>? disks));
        Assert.Equal(
            [("shelf-a", "shelf-a-0a1b2c3d", null), ("shelf-b", null, DiskProblems.Unmeasured)],
            disks.Select(disk => (disk.Folder, disk.Name, disk.Problem)));
        Assert.Equal(("ext4", 40L, 100L), (disks[0].Filesystem, disks[0].FreeBytes, disks[0].TotalBytes));
    }

    [Fact(DisplayName = "every answer about storage and about disks is handed, as the driver gave it, to whoever keeps the disks")]
    public async Task EveryAnswerAboutStorageAndDisksIsHandedOn()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: [DriverCapabilities.Storage, DriverCapabilities.RecordingDisks]));
        driver.Storage =
        [
            new StorageRootDto { Name = "primary", FreeBytes = 10, TotalBytes = 20, Writable = true },
            new StorageRootDto { Name = "shelf-a-0a1b2c3d", Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9, Writable = true },
        ];
        driver.Disks = [new StorageDiskDto { Folder = "shelf-a", FreeBytes = 5, TotalBytes = 9, Name = "shelf-a-0a1b2c3d" }];
        HeardDiskAnswers heard = new();
        using DriverIpcClient client = ClientFor(socketPath, NullLogger<DriverIpcClient>.Instance, heard);

        await client.GetStorageAsync(CancellationToken.None);
        await client.GetDisksAsync(CancellationToken.None);

        Assert.Equal(
            [("primary", null), ("shelf-a-0a1b2c3d", "shelf-a")],
            Assert.Single(heard.Storage).Select(root => (root.Name, root.Folder)));
        Assert.Equal(
            [("shelf-a-0a1b2c3d", "shelf-a")],
            Assert.Single(heard.Disks).Select(disk => (disk.Name, (string?)disk.Folder)));
    }

    [Fact(DisplayName = "an answer the driver did not give is handed to nobody")]
    public async Task AnAnswerTheDriverDidNotGiveIsHandedToNobody()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-old", capabilities: [DriverCapabilities.Recording]));
        HeardDiskAnswers heard = new();
        using DriverIpcClient client = ClientFor(socketPath, NullLogger<DriverIpcClient>.Instance, heard);

        await client.GetStorageAsync(CancellationToken.None);
        await client.GetDisksAsync(CancellationToken.None);

        Assert.Empty(heard.Storage);
        Assert.Empty(heard.Disks);
    }

    [Fact(DisplayName = "a driver that does not declare recordingDisks is not asked for its disks")]
    public async Task ADriverThatDoesNotFindDisksIsNotAskedForThem()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-old", capabilities: [DriverCapabilities.Storage]));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<IReadOnlyList<StorageDiskDto>> call = await client.GetDisksAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("capabilityMissing", call.Problem?.Title);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Disks));
    }

    [Fact(DisplayName = "FR-002: reads the driver's lines after the one named, as many as asked for")]
    public async Task ReadsTheDriversLinesAfterTheOneNamed()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("boot-a", capabilities: [DriverCapabilities.Logs]));
        driver.Logs = (after, limit) => new DriverLogsDto
        {
            BootId = "boot-a",
            Lines =
            [
                new DriverLogLineDto
                {
                    Seq = after + 1,
                    At = new DateTimeOffset(2031, 3, 4, 12, 0, 0, TimeSpan.Zero),
                    Level = DriverLogLevel.Error,
                    Category = "Made.Up.Tuning",
                    Message = $"after {after}, up to {limit}",
                    Exception = "System.IO.IOException: made up",
                },
            ],
        };
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverLogsDto> call = await client.GetLogsAsync(41, 500, CancellationToken.None);

        Assert.True(call.TryGetValue(out DriverLogsDto? logs));
        Assert.Equal("?after=41&limit=500", driver.LastLogsQuery);
        Assert.Equal("boot-a", logs.BootId);
        DriverLogLineDto line = Assert.Single(logs.Lines);
        Assert.Equal(
            (42L, DriverLogLevel.Error, "Made.Up.Tuning", "after 41, up to 500", "System.IO.IOException: made up"),
            (line.Seq, line.Level, line.Category, line.Message, line.Exception));
    }

    [Fact(DisplayName = "FR-002: the driver's levels are read as it writes them, in lower case")]
    public async Task TheDriversLevelsAreReadInLowerCase()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("boot-a", capabilities: [DriverCapabilities.Logs]));
        driver.RawBodyByPath[DriverEndpoints.Logs] =
            """{"bootId":"boot-a","lines":[{"seq":1,"at":"2031-03-04T12:00:00.123+00:00","level":"warning","category":"Made.Up","message":"one","exception":null},{"seq":2,"at":"2031-03-04T12:00:01+00:00","level":"critical","category":"Made.Up","message":"two","exception":null}]}""";
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverLogsDto> call = await client.GetLogsAsync(0, 500, CancellationToken.None);

        Assert.True(call.TryGetValue(out DriverLogsDto? logs));
        Assert.Equal([DriverLogLevel.Warning, DriverLogLevel.Critical], logs.Lines.Select(line => line.Level));
        Assert.Equal(new DateTimeOffset(2031, 3, 4, 12, 0, 0, 123, TimeSpan.Zero), logs.Lines[0].At);
    }

    [Fact(DisplayName = "FR-006: a driver that does not offer its lines is not asked for them")]
    public async Task ADriverThatDoesNotOfferItsLinesIsNotAskedForThem()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("boot-old"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverLogsDto> call = await client.GetLogsAsync(0, 500, CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("capabilityMissing", call.Problem?.Title);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Logs));
    }

    [Fact(DisplayName = "FR-002: the lines of a boot are asked for by naming the boot, and the boots the driver still holds come back with them")]
    public async Task TheLinesOfABootAreAskedForByNamingTheBoot()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("boot-c", capabilities: [DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs]));
        driver.BootLogs = (bootId, after, limit) => new DriverLogsDto
        {
            BootId = bootId,
            PreviousBoots = ["boot-a", "boot-b"],
            Lines =
            [
                new DriverLogLineDto
                {
                    Seq = after + 1,
                    At = new DateTimeOffset(2031, 3, 4, 12, 0, 0, TimeSpan.Zero),
                    Level = DriverLogLevel.Information,
                    Category = "Made.Up.Tuning",
                    Message = $"after {after}, up to {limit}",
                },
            ],
        };
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverLogsDto> call = await client.GetBootLogsAsync("boot-a", 41, 500, CancellationToken.None);

        Assert.True(call.TryGetValue(out DriverLogsDto? logs));
        Assert.Equal("?boot=boot-a&after=41&limit=500", driver.LastLogsQuery);
        Assert.Equal("boot-a", logs.BootId);
        Assert.Equal(["boot-a", "boot-b"], logs.PreviousBoots);
        Assert.Equal("after 41, up to 500", Assert.Single(logs.Lines).Message);
    }

    [Fact(DisplayName = "FR-002: a driver that does not keep earlier boots is not asked for the lines of a boot")]
    public async Task ADriverThatDoesNotKeepEarlierBootsIsNotAskedForTheLinesOfABoot()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("boot-c", capabilities: [DriverCapabilities.Logs]));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverLogsDto> call = await client.GetBootLogsAsync("boot-a", 0, 500, CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("capabilityMissing", call.Problem?.Title);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Logs));
    }

    [Fact(DisplayName = "FR-002: a boot named in a way no path can carry is refused without asking the driver")]
    public async Task ABootNoPathCanCarryIsRefusedWithoutAskingTheDriver()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("boot-c", capabilities: [DriverCapabilities.Logs, DriverCapabilities.PreviousBootLogs]));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<DriverLogsDto> call = await client.GetBootLogsAsync("../boot-a", 0, 500, CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Logs));
    }

    [Fact]
    public async Task ReadsTheCardTheDriverLastHeardFrom()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: [DriverCapabilities.CardIdentification]));
        driver.Card = new ConditionalAccessCardDto { CaSystemId = 5, CardId = "0A0B0C0D0E0F" };
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<ConditionalAccessCardDto> call = await client.GetConditionalAccessCardAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out ConditionalAccessCardDto? card));
        Assert.Equal(5, card.CaSystemId);
        Assert.Equal("0A0B0C0D0E0F", card.CardId);
    }

    [Fact]
    public async Task ADriverThatCannotNameItsCardIsNotAskedForIt()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-old"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<ConditionalAccessCardDto> call = await client.GetConditionalAccessCardAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("capabilityMissing", call.Problem?.Title);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.ConditionalAccessCard));
    }

    [Fact]
    public async Task ReadsTheLedgerWithItsDriftHashes()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.Ledger = new TunerLedgerDto
        {
            Tuners = [new TunerConfigEntry { DeviceId = "adapter0", LnbPower = true }],
            LoadedHash = "aaaa",
            SavedHash = "bbbb",
        };
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerLedgerDto> call = await client.GetTunerLedgerAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out TunerLedgerDto? ledger));
        Assert.Equal("adapter0", Assert.Single(ledger.Tuners).DeviceId);
        Assert.True(ledger.HasDrifted());
    }

    [Fact]
    public async Task ReplacesTheLedgerAndReadsTheAnswerBack()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.Ledger = new TunerLedgerDto
        {
            Tuners = [new TunerConfigEntry { DeviceId = "adapter0", Disabled = true }],
            LoadedHash = "cccc",
            SavedHash = "cccc",
        };
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerLedgerDto> call = await client.ReplaceTunerLedgerAsync(
            [new TunerConfigEntry { DeviceId = "adapter0", Disabled = true }],
            expectedSavedHash: null,
            CancellationToken.None);

        Assert.True(call.TryGetValue(out TunerLedgerDto? ledger));
        Assert.False(ledger.HasDrifted());
        Assert.Equal("adapter0", Assert.Single(driver.LastReplacedLedger!).DeviceId);
        Assert.True(driver.LastReplacedLedger![0].Disabled);
    }

    [Fact]
    public async Task AnEmptyLedgerReplacementSurfacesTheDriversRefusal()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerLedgerDto> call = await client.ReplaceTunerLedgerAsync([], expectedSavedHash: null, CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("emptyLedger", call.Problem?.Title);
    }

    [Fact]
    public async Task ALedgerNamingAnUnknownDeviceSurfacesTheDriversRefusal()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.RefusalsByPath[DriverEndpoints.Tuners] = new FakeDriver.Refusal(
            400,
            new DriverProblem("unknownDevice", ["This driver detected no device called 'adapter9'."]));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerLedgerDto> call = await client.ReplaceTunerLedgerAsync(
            [new TunerConfigEntry { DeviceId = "adapter9" }],
            expectedSavedHash: null,
            CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("unknownDevice", call.Problem?.Title);
    }

    [Fact]
    public async Task ALedgerReplacementCarriesTheReadingItWasMadeFromWhenItHasOne()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        using DriverIpcClient client = ClientFor(socketPath);

        await client.ReplaceTunerLedgerAsync(
            [new TunerConfigEntry { DeviceId = "adapter0" }],
            expectedSavedHash: "read-before",
            CancellationToken.None);

        Assert.Equal("read-before", driver.LastLedgerRevision);

        await client.ReplaceTunerLedgerAsync(
            [new TunerConfigEntry { DeviceId = "adapter0" }],
            expectedSavedHash: null,
            CancellationToken.None);

        Assert.Null(driver.LastLedgerRevision);
    }

    [Fact]
    public async Task SwitchingLnbPowerNamesTheOneTunerAndTheFlagAndReadsTheLedgerBack()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.Ledger = new TunerLedgerDto
        {
            Tuners = [new TunerConfigEntry { DeviceId = "adapter1", LnbPower = true, Kind = TunerKind.Satellite }],
            LoadedHash = "aaaa",
            SavedHash = "bbbb",
        };
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerLedgerDto> call = await client.SwitchLnbPowerAsync("adapter1", on: true, CancellationToken.None);

        Assert.True(call.TryGetValue(out TunerLedgerDto? ledger));
        Assert.True(ledger.HasDrifted());
        Assert.Equal("adapter1", driver.LastLnbSwitchedDeviceId);
        Assert.True(driver.LastLnbSwitch?.LnbPower);
    }

    [Fact]
    public async Task TogglesATunerAndReadsTheAnsweredSnapshot()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.Tuners =
        [
            new TunerSnapshot("adapter0", TunerKind.Terrestrial, TunerState.Disabled),
        ];
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerSnapshot> call = await client.ToggleTunerAsync("adapter0", disabled: true, CancellationToken.None);

        Assert.True(call.TryGetValue(out TunerSnapshot? tuner));
        Assert.Equal("adapter0", tuner.DeviceId);
        Assert.True(tuner.Toggled);
        Assert.Equal("adapter0", driver.LastToggledDeviceId);
        Assert.True(driver.LastToggle?.Disabled);
    }

    [Fact]
    public async Task AToggleForATunerTheDriverDoesNotHoldSurfacesTheProblem()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerSnapshot> call = await client.ToggleTunerAsync("adapter9", disabled: false, CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("noSuchTuner", call.Problem?.Title);
    }

    [Fact]
    public async Task ADeviceIdOutsideTheShapeIsRefusedWithoutReachingTheDriver()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<TunerSnapshot> call = await client.ToggleTunerAsync("../etc/shadow", disabled: true, CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("badDeviceId", call.Problem?.Title);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Health));
    }

    [Theory]
    [InlineData("detected")]
    [InlineData("ledgerRead")]
    [InlineData("ledgerReplace")]
    [InlineData("lnbPower")]
    [InlineData("toggle")]
    public async Task ACallTheDriverDoesNotDeclareIsRefusedLocallyInsteadOfAsARawNotFound(string surface)
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-old"));
        using DriverIpcClient client = ClientFor(socketPath);

        (DriverCallOutcome Outcome, DriverProblem? Problem) outcome = surface switch
        {
            "detected" => Of(await client.GetDetectedDevicesAsync(CancellationToken.None)),
            "ledgerRead" => Of(await client.GetTunerLedgerAsync(CancellationToken.None)),
            "ledgerReplace" => Of(await client.ReplaceTunerLedgerAsync(
                [new TunerConfigEntry { DeviceId = "adapter0" }],
                expectedSavedHash: null,
                CancellationToken.None)),
            "lnbPower" => Of(await client.SwitchLnbPowerAsync("adapter0", on: true, CancellationToken.None)),
            _ => Of(await client.ToggleTunerAsync("adapter0", disabled: true, CancellationToken.None)),
        };

        Assert.Equal(DriverCallOutcome.Refused, outcome.Outcome);
        Assert.Equal("capabilityMissing", outcome.Problem?.Title);
        Assert.NotEmpty(outcome.Problem!.Problems);
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.DevicesDetected));
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.TunerLedger));
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Tuners));
        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Tuner("adapter0")));
    }

    [Fact]
    public async Task AMissingSocketMakesTheNewCallsUnreachableNotAnException()
    {
        using DriverIpcClient client = ClientFor(NewSocketPath());

        DriverCall<TunerLedgerDto> call = await client.GetTunerLedgerAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.NotNull(call.Failure);
    }

    [Fact]
    public async Task ATypedTuneTravelsToTheDriverBesideTheOlderFields()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        using DriverIpcClient client = ClientFor(socketPath);

        var tune = TuneParams.Bs(15, 50001);

        DriverCall<SessionSnapshot> call = await client.StartSessionAsync(
            new StartSessionRequest
            {
                SessionId = SessionId.Parse("scan-1"),
                Purpose = SessionPurpose.Scan,
                Tuning = tune.ToLegacyRequest(),
                Tune = tune,
            },
            CancellationToken.None);

        Assert.True(call.TryGetValue(out SessionSnapshot? snapshot));
        Assert.Equal("scan-1", snapshot.SessionId.Value);
        Assert.Equal(TuneSystem.IsdbSBs, driver.LastStartRequest?.Tune?.System);
        Assert.Equal(15, driver.LastStartRequest?.Tune?.IsdbSBs?.BsChannel);
        Assert.Equal(50001, driver.LastStartRequest?.Tune?.IsdbSBs?.Tsid);
        Assert.Equal(15, driver.LastStartRequest?.Tuning.PhysicalChannel);
    }

    private static (DriverCallOutcome Outcome, DriverProblem? Problem) Of<T>(DriverCall<T> call)
        => (call.Outcome, call.Problem);

    [Fact]
    public async Task StartsASessionAndReadsTheCreatedSnapshot()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<SessionSnapshot> call = await client.StartSessionAsync(
            new StartSessionRequest
            {
                SessionId = SessionId.Parse("rec-1"),
                Purpose = SessionPurpose.Recording,
                Tuning = new TuningRequest(TunerKind.Terrestrial, 55),
                OutputRoot = "primary",
                EndsAt = DateTimeOffset.UtcNow.AddHours(1),
            },
            CancellationToken.None);

        Assert.True(call.TryGetValue(out SessionSnapshot? snapshot));
        Assert.Equal("rec-1", snapshot.SessionId.Value);
    }

    [Fact]
    public async Task AHurriedSurveyIsAskedOfADriverThatPredatesItAsAnOrdinaryOne()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<SessionSnapshot> call = await client.StartSessionAsync(
            SurveyFor(SessionPurpose.SurveyNow),
            CancellationToken.None);

        Assert.True(call.TryGetValue(out SessionSnapshot? snapshot));
        Assert.Equal(SessionPurpose.Survey, driver.LastStartRequest?.Purpose);
        Assert.Equal(SessionPurpose.Survey, snapshot.Purpose);
    }

    [Fact]
    public async Task AHurriedSurveyIsAskedForPlainlyOfADriverThatDeclaresIt()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor(
                "instance-a",
                capabilities: [.. TunerKeepingCapabilities, .. SessionPurposes.Capabilities]));
        using DriverIpcClient client = ClientFor(socketPath);

        await client.StartSessionAsync(SurveyFor(SessionPurpose.SurveyNow), CancellationToken.None);

        Assert.Equal(SessionPurpose.SurveyNow, driver.LastStartRequest?.Purpose);
    }

    [Fact]
    public async Task APurposeWithNothingOlderToFallBackOnNeverReachesTheDriver()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<SessionSnapshot> call = await client.StartSessionAsync(
            SurveyFor((SessionPurpose)99),
            CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal(SessionRefusalTitles.CapabilityMissing, call.Problem?.Title);
        Assert.Null(driver.LastStartRequest);
    }

    [Fact]
    public async Task ARecordingIsSentWithoutFirstAskingTheDriverWhatItAccepts()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        await client.StartSessionAsync(SurveyFor(SessionPurpose.Recording), CancellationToken.None);

        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Health));
        Assert.Equal(SessionPurpose.Recording, driver.LastStartRequest?.Purpose);
    }

    private static StartSessionRequest SurveyFor(SessionPurpose purpose)
        => new()
        {
            SessionId = SessionId.Parse("epg-1"),
            Purpose = purpose,
            Tuning = new TuningRequest(TunerKind.Terrestrial, 55),
        };

    [Fact]
    public async Task AStopAcknowledgedWithoutABodyStillReachesTheDriver()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<SessionSnapshot> call = await client.StopSessionAsync(
            SessionId.Parse("rec-1"),
            "walk over & done",
            CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Reached, call.Outcome);
        Assert.False(call.TryGetValue(out _));
        Assert.Equal("walk over & done", driver.LastStopReason);
    }

    [Fact]
    public async Task AnAbortedSessionStreamSurfacesAsAFailedReadNotACleanEnd()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<Stream> call = await client.OpenSessionStreamAsync(
            SessionId.Parse("rec-1"),
            DriverEndpoints.ViewerSubscriber,
            CancellationToken.None);

        Assert.True(call.TryGetValue(out Stream? stream));
        await using (stream)
        {
            int received = 0;
            byte[] buffer = new byte[188];

            while (received < buffer.Length)
            {
                int read = await stream.ReadAsync(
                    buffer.AsMemory(received),
                    CancellationToken.None);
                Assert.NotEqual(0, read);
                received += read;
            }

            driver.StreamAbortGate.Release();

            Exception error = await Record.ExceptionAsync(async () =>
            {
                using var sink = new MemoryStream();
                await stream.CopyToAsync(sink, CancellationToken.None);
            });

            Assert.True(
                error is IOException or HttpRequestException,
                $"Expected a broken read, got: {error?.GetType().Name ?? "a clean end"}");
        }
    }

    [Fact]
    public async Task ReadsSignalNamesFromTheEventStream()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<Stream> call = await client.OpenEventsAsync(CancellationToken.None);

        Assert.True(call.TryGetValue(out Stream? stream));
        await using (stream)
        {
            driver.Signal("tuners");
            driver.Signal("sessions");

            var names = new List<string>();

            await foreach (string name in SseFrames.ReadNamesAsync(
                stream,
                CancellationToken.None))
            {
                names.Add(name);

                if (names.Count == 2)
                {
                    break;
                }
            }

            Assert.Equal(["tuners", "sessions"], names);
        }
    }

    [Fact]
    public async Task ARefusedEventSubscriptionSurfacesTheProblem()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.RefuseEverythingWith = new DriverProblem("draining", ["No further events."]);
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<Stream> call = await client.OpenEventsAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Refused, call.Outcome);
        Assert.Equal("draining", call.Problem?.Title);
    }

    [Fact]
    public async Task TheReasonACallCouldNotBeMadeCarriesNoPartOfWhereTheSocketIs()
    {
        string wherever = Path.Combine(
            Directory.CreateTempSubdirectory("carina-ipc-").FullName,
            new string('x', 200) + ".sock");
        using DriverIpcClient client = ClientFor(wherever);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.NotNull(call.Failure);

        foreach (string segment in WhereItIs(wherever))
        {
            Assert.DoesNotContain(segment, call.Failure, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ThatSamePathIsWhatTheRuntimePutsInTheExceptionItThrows()
    {
        string wherever = Path.Combine(
            Directory.CreateTempSubdirectory("carina-ipc-").FullName,
            new string('x', 200) + ".sock");

        ArgumentOutOfRangeException refused = Assert.Throws<ArgumentOutOfRangeException>(
            () => new UnixDomainSocketEndPoint(wherever));

        Assert.Contains(wherever, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReasonStillNamesWhatTheSocketItselfSaid()
    {
        string absent = NewSocketPath();
        using DriverIpcClient client = ClientFor(absent);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);
        SocketError said = await WhatTheSocketSaysAsync(absent);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.Equal($"The driver's socket could not be reached ({said}).", call.Failure);
    }

    [Fact]
    public async Task WhereTheSocketIsGoesToTheLogRatherThanToTheCaller()
    {
        string absent = NewSocketPath();
        var kept = new KeptLog();
        using DriverIpcClient client = ClientFor(absent, kept);

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.Contains(absent, Assert.Single(kept.Lines), StringComparison.Ordinal);
        Assert.DoesNotContain(absent, call.Failure!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACallThatCouldNotBeMadeHandsItsExceptionToTheCallerAndWritesOnlyForDebugging()
    {
        string absent = NewSocketPath();
        WrittenLines log = new();
        using DriverIpcClient client = ClientFor(absent, log.For<DriverIpcClient>());

        DriverCall<DriverHello> call = await client.GetHealthAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.NotNull(call.Cause);
        Assert.Empty(log.Kept);

        WrittenLine written = Assert.Single(log.At(LogLevel.Debug));

        Assert.Same(call.Cause, written.Thrown);
        Assert.Equal(absent, written.Value("Socket"));
        Assert.Equal(call.Failure, written.Value("Reason"));
    }

    [Fact]
    public async Task ADriverAnsweringSomethingUnreadableIsSaidToBeUnreadableRatherThanQuoted()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: TunerKeepingCapabilities));
        driver.RawBodyByPath[DriverEndpoints.Tuners] = "{ this is not the answer of anything";
        using DriverIpcClient client = ClientFor(socketPath);

        DriverCall<IReadOnlyList<TunerSnapshot>> call = await client.GetTunersAsync(CancellationToken.None);

        Assert.Equal(DriverCallOutcome.Unreachable, call.Outcome);
        Assert.Equal("The driver answered with something this app could not read.", call.Failure);
    }

    [Fact(DisplayName = "BR-D-022: the app waits for a session start longer than the driver may take to answer one")]
    [SupportedOSPlatform("linux")]
    public void TheAppWaitsForASessionStartLongerThanTheDriverMayTakeToAnswerOne()
    {
        TimeSpan theDriverMayTake =
            TunerSessionManager.HandOverLimit
            + TunerSessionManager.HandOverLimit
            + DvbTunerSettings.Default.LockPatience;

        Assert.True(
            DriverIpcClient.SessionStartPatience > theDriverMayTake,
            $"A start may wait {TunerSessionManager.HandOverLimit} for a session still starting, "
            + $"{TunerSessionManager.HandOverLimit} for what it displaces to let go and "
            + $"{DvbTunerSettings.Default.LockPatience} for the lock, {theDriverMayTake} in all, "
            + $"and the app gives up after {DriverIpcClient.SessionStartPatience}.");
    }

    [Fact(DisplayName = "BR-D-022: every other call is still given up on sooner than a session start")]
    public void EveryOtherCallIsStillGivenUpOnSoonerThanASessionStart()
        => Assert.True(DriverIpcClient.RequestPatience < DriverIpcClient.SessionStartPatience);

    private static IReadOnlyList<string> WhereItIs(string socketPath)
        => [socketPath, Path.GetDirectoryName(socketPath)!, Path.GetFileName(socketPath)];

    private static async Task<SocketError> WhatTheSocketSaysAsync(string socketPath)
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath));
        }
        catch (SocketException refused)
        {
            return refused.SocketErrorCode;
        }

        throw new InvalidOperationException($"Something is listening on {socketPath}, so nothing was refused.");
    }
}

internal sealed class KeptLog : ILogger<DriverIpcClient>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
        => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        Lines.Add(formatter(state, exception));
    }
}

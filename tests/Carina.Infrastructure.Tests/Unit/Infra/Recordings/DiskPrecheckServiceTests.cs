using Carina.Domain.Driver;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class DiskPrecheckServiceTests
{
    private const string DiskA = "disk-a-0000000a";

    private const string DiskB = "disk-b-0000000b";

    private static readonly DateTime Noon = new(2026, 8, 26, 12, 0, 0, DateTimeKind.Utc);

    private static readonly OutputRoot Recorded = new("recorded");

    private static readonly RecordingSettings Settings = new(
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        Recorded,
        RecordingSettings.HoldingAnUnannouncedEnd);

    [Fact]
    public async Task ADriverThatCouldNotBeReachedLeavesTheRootsUnknownRatherThanUndeclared()
    {
        DiskPrecheckVerdict verdict = await Weighing(
            DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there."));

        Assert.Equal(DiskShortfall.RootsUnknown, verdict.Shortfall);
        Assert.Equal(1, verdict.Weighed);
    }

    [Fact]
    public async Task EveryShortfallComesBackAsAVerdictSoNothingHereCanStopARecording()
    {
        (DiskShortfall Expected, DriverCall<IReadOnlyList<StorageRootDto>> Answer)[] cases =
        [
            (DiskShortfall.RootsUnknown, DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("no socket")),
            (DiskShortfall.RootUndeclared, Answering()),
            (DiskShortfall.RootUnmeasured, Answering(new StorageRootDto { Name = "recorded" })),
            (DiskShortfall.NoRoomLeft, Answering(Room(free: 0))),
            (DiskShortfall.RootNotWritable, Answering(Room(free: 100_000_000_000L, writable: false))),
            (DiskShortfall.ShortOfTheEstimate, Answering(Room(free: 1))),
        ];

        List<DiskShortfall> named = [];

        foreach ((DiskShortfall expected, DriverCall<IReadOnlyList<StorageRootDto>> answer) in cases)
        {
            DiskPrecheckVerdict verdict = await Weighing(answer);

            Assert.Equal(expected, verdict.Shortfall);
            Assert.False(verdict.HasRoom);
            Assert.Equal(1, verdict.Weighed);
            Assert.NotNull(verdict.Shortfall);

            named.Add(verdict.Shortfall.Value);
        }

        Assert.Equal(Enum.GetValues<DiskShortfall>().Order(), named.Order());
    }

    [Fact]
    public async Task ARootWithRoomToSpareIsNoFindingAtAll()
    {
        DiskPrecheckVerdict verdict = await Weighing(Answering(Room(free: 100_000_000_000L)));

        Assert.True(verdict.HasRoom);
        Assert.Null(verdict.Shortfall);
        Assert.Equal((Int128)7_425_000_000L, verdict.EstimatedBytes);
    }

    [Fact]
    public async Task TheRecordingsAlreadyRunningOnTheDiskReachItsEstimate()
    {
        RecordingDemand running = new(TunerKind.Satellite, Noon.AddMinutes(-30), Noon.AddMinutes(30));

        DiskPrecheckVerdict verdict = await Weighing(
            Answering(Room(free: 100_000_000_000L)),
            [new RootDemand(Recorded, running), new RootDemand(new OutputRoot("archive"), running)]);

        Assert.Equal((Int128)(7_425_000_000L + 2_745_000_000L), verdict.EstimatedBytes);
        Assert.Equal(2, verdict.Weighed);
    }

    [Fact(DisplayName = "5.3: a start does not use an answer of five seconds or older, and starts inside five seconds share one answer")]
    public async Task AStartAsksAgainOnceTheAnswerIsFiveSecondsOld()
    {
        ScriptedDriverClient client = new() { StorageAnswer = Answering(Room(free: 100_000_000_000L)) };
        WoundClock clock = new(DateTimeOffset.UnixEpoch);
        DiskPrecheckService service = Serving(client, clock);

        await StartAsync(service);
        clock.Wind(DiskPrecheckService.FreshForAStart - TimeSpan.FromTicks(1));
        await StartAsync(service);

        Assert.Equal(1, client.StorageReads);

        clock.Wind(TimeSpan.FromTicks(1));
        await StartAsync(service);

        Assert.Equal(2, client.StorageReads);
    }

    [Fact(DisplayName = "weighing a retry does not make the driver measure again inside the rest between reads")]
    public async Task WeighingARetryUsesTheAnswerHeld()
    {
        ScriptedDriverClient client = new() { StorageAnswer = Answering(Room(free: 100_000_000_000L)) };
        WoundClock clock = new(DateTimeOffset.UnixEpoch);
        DiskPrecheckService service = Serving(client, clock);

        await service.ForARetryAsync([], Starting(), [], Noon, CancellationToken.None);
        clock.Wind(TimeSpan.FromSeconds(30));
        await service.ForARetryAsync([], Starting(), [], Noon, CancellationToken.None);

        Assert.Equal(1, client.StorageReads);
    }

    [Fact(DisplayName = "4.5: with no row, the one root the settings name is where a recording goes, whatever the driver says of itself")]
    public async Task WithNoRowTheConfiguredRootIsWhereARecordingGoes()
    {
        ScriptedDriverClient client = new() { StorageAnswer = Answering(Room(free: 1), Named(DiskA, 100_000_000_000L)) };

        foreach (HeldDriverObservation status in new[]
        {
            new HeldDriverObservation(),
            DiskPlacing.ADriverThatChoosesDisks(),
            DiskPlacing.ADriverFromBeforeDisksWereChosen(),
        })
        {
            RecordingPlacement placement = await StartAsync(Serving(client, status: status));

            Assert.Equal(Recorded, Assert.Single(placement.InOrder).Root);
        }
    }

    [Fact(DisplayName = "the disks switched on are weighed against each other with a driver that chooses disks, and before the driver has said what it is")]
    public async Task TheDisksSwitchedOnAreWeighedAgainstEachOther()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(Room(free: 50_000_000_000L), Named(DiskA, 100_000_000_000L), Named(DiskB, 900_000_000_000L)),
        };
        RecordingDisk[] rows = [Row(DiskA, inUse: true), Row(DiskB, inUse: false)];

        foreach (HeldDriverObservation status in new[] { new HeldDriverObservation(), DiskPlacing.ADriverThatChoosesDisks() })
        {
            RecordingPlacement placement = await StartAsync(Serving(client, status: status), rows);

            Assert.Equal([DiskA, "recorded"], placement.InOrder.Select(placed => placed.Root.Value));
        }
    }

    [Fact(DisplayName = "4.5: a driver from before disks were chosen records to the configured root though it is switched off and another disk is fixed")]
    public async Task AnOlderDriverRecordsToTheConfiguredRootWhateverTheSwitchesSay()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(Room(free: 50_000_000_000L), Named(DiskA, 100_000_000_000L)),
        };
        DiskPrecheckService service = Serving(client, status: DiskPlacing.ADriverFromBeforeDisksWereChosen());
        RecordingDisk[] rows = [Row("recorded", inUse: false), Row(DiskA, inUse: true, isFixed: true)];

        RecordingPlacement starting = await StartAsync(service, rows);
        RecordingPlacement retrying = await service.ForARetryAsync(rows, Starting(), [], Noon, CancellationToken.None);

        Assert.Equal(Recorded, Assert.Single(starting.InOrder).Root);
        Assert.Null(starting.Fixed);
        Assert.Equal(Recorded, Assert.Single(retrying.InOrder).Root);
    }

    [Fact(DisplayName = "6: a disk the driver refused goes last the next time that reservation is started, and only for that reservation")]
    public async Task ADiskTheDriverRefusedGoesLastForThatReservation()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(Named(DiskA, 900_000_000_000L), Named(DiskB, 100_000_000_000L)),
        };
        DiskPrecheckService service = Serving(client);
        RecordingDisk[] rows = [Row("recorded", inUse: false), Row(DiskA, inUse: true), Row(DiskB, inUse: true)];
        ReservationId refusedFor = ReservationId.New();

        service.Refused(refusedFor, new OutputRoot(DiskA), DiskPassedOver.NotWritable);

        Assert.Equal([DiskB, DiskA], Order(await StartAsync(service, rows, refusedFor)));
        Assert.Equal([DiskA, DiskB], Order(await StartAsync(service, rows, ReservationId.New())));
        Assert.Equal(
            [DiskA, DiskB],
            Order(await service.ForARetryAsync(rows, Starting(), [], Noon, CancellationToken.None)));
    }

    [Fact(DisplayName = "a refusal is forgotten once the reservation has started, and once the reservation is no longer due")]
    public async Task ARefusalIsForgottenOnceTheReservationStartedOrIsNoLongerDue()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(Named(DiskA, 900_000_000_000L), Named(DiskB, 100_000_000_000L)),
        };
        DiskPrecheckService service = Serving(client);
        RecordingDisk[] rows = [Row("recorded", inUse: false), Row(DiskA, inUse: true), Row(DiskB, inUse: true)];
        ReservationId started = ReservationId.New();
        ReservationId gone = ReservationId.New();
        ReservationId stillDue = ReservationId.New();

        foreach (ReservationId reservation in new[] { started, gone, stillDue })
        {
            service.Refused(reservation, new OutputRoot(DiskA), DiskPassedOver.NotFound);
        }

        service.Started(started);
        service.KeepOnly(new HashSet<Guid> { started.Value, stillDue.Value });

        Assert.Equal([DiskA, DiskB], Order(await StartAsync(service, rows, started)));
        Assert.Equal([DiskA, DiskB], Order(await StartAsync(service, rows, gone)));
        Assert.Equal([DiskB, DiskA], Order(await StartAsync(service, rows, stillDue)));
    }

    [Fact(DisplayName = "6: while the driver gives no answer about its disks, a start is placed by what was last measured of each")]
    public async Task WhileTheDriverGivesNoAnswerAStartIsPlacedByWhatWasLastMeasured()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(Named(DiskA, 100_000_000_000L), Named(DiskB, 900_000_000_000L)),
        };
        WoundClock clock = new(DateTimeOffset.UnixEpoch);
        DiskPrecheckService service = Serving(client, clock);
        RecordingDisk[] rows = [Row("recorded", inUse: false), Row(DiskA, inUse: true), Row(DiskB, inUse: true)];

        await StartAsync(service, rows);

        client.StorageAnswer = DriverCall<IReadOnlyList<StorageRootDto>>.Unreachable("The socket was not there.");
        clock.Wind(DiskPrecheckService.FreshForAStart);

        RecordingPlacement placement = await StartAsync(service, rows);

        Assert.Equal([DiskB, DiskA], Order(placement));
        Assert.All(placement.InOrder, placed => Assert.Equal(DiskShortfall.RootsUnknown, placed.Verdict.Shortfall));
    }

    [Fact(DisplayName = "a start does not go to a disk whose folder this process does not see while another disk in use has room, and looks at the folders of the disks in use alone")]
    public async Task AStartDoesNotGoToADiskThisProcessDoesNotSee()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(
                Named(DiskA, 900_000_000_000L) with { Folder = "shelf-a" },
                Named(DiskB, 100_000_000_000L) with { Folder = "shelf-b" }),
        };
        HeldDiskFolderSight sight = new();
        sight.Hidden.Add("shelf-a");
        RecordingDisk[] rows =
        [
            Row("recorded", inUse: false),
            Row(DiskA, inUse: true, folder: "shelf-a"),
            Row(DiskB, inUse: true, folder: "shelf-b"),
            Row("disk-c-0000000c", inUse: false, folder: "shelf-c"),
        ];

        RecordingPlacement placement = await StartAsync(Serving(client, sight: sight), rows);

        Assert.Equal([DiskB, DiskA], Order(placement));
        Assert.Equal([("shelf-a", true), ("shelf-b", true)], sight.Asked.Order());
    }

    [Fact(DisplayName = "5.3: a folder that does not answer holds a start up for three seconds at most, counts as not seen, and is not waited for again by the next start of the same round")]
    public async Task AFolderThatDoesNotAnswerHoldsAStartUpForThreeSecondsAtMost()
    {
        ScriptedDriverClient client = new()
        {
            StorageAnswer = Answering(
                Named(DiskA, 900_000_000_000L) with { Folder = "shelf-a" },
                Named(DiskB, 100_000_000_000L) with { Folder = "shelf-b" }),
        };
        HeldDiskFolderSight sight = new();
        sight.Silent.Add("shelf-a");
        HandTurnedClock clock = new();
        DiskPrecheckService service = DiskPlacing.Service(client, clock, settings: Settings, sight: sight);
        RecordingDisk[] rows =
        [
            Row("recorded", inUse: false),
            Row(DiskA, inUse: true, folder: "shelf-a"),
            Row(DiskB, inUse: true, folder: "shelf-b"),
        ];

        Task<RecordingPlacement> waiting = StartAsync(service, rows);
        await Eventually.Happens(() => clock.Pending is 1, "the start never waited for the folder that does not answer");
        bool startedBeforeTheLimit = waiting.IsCompleted;
        clock.Turn(DiskFolderLooks.Longest);
        RecordingPlacement first = await waiting;
        RecordingPlacement second = await StartAsync(service, rows);

        Assert.Equal(TimeSpan.FromSeconds(3), DiskFolderLooks.Longest);
        Assert.False(startedBeforeTheLimit);
        Assert.Equal([DiskB, DiskA], Order(first));
        Assert.Equal([DiskB, DiskA], Order(second));
        Assert.Equal(1, sight.Asked.Count(asked => asked.Folder == "shelf-a"));
    }

    private static string[] Order(RecordingPlacement placement) => [.. placement.InOrder.Select(placed => placed.Root.Value)];

    private static async Task<DiskPrecheckVerdict> Weighing(
        DriverCall<IReadOnlyList<StorageRootDto>> answer,
        IReadOnlyList<RootDemand>? running = null)
    {
        RecordingPlacement placement = await Serving(new ScriptedDriverClient { StorageAnswer = answer })
            .ForAStartAsync(ReservationId.New(), [], Starting(), running ?? [], Noon, CancellationToken.None);

        return Assert.Single(placement.InOrder).Verdict;
    }

    private static Task<RecordingPlacement> StartAsync(
        DiskPrecheckService service,
        IReadOnlyList<RecordingDisk>? rows = null,
        ReservationId? reservation = null)
        => service.ForAStartAsync(
            reservation ?? ReservationId.New(),
            rows ?? [],
            Starting(),
            [],
            Noon,
            CancellationToken.None);

    private static DiskPrecheckService Serving(
        ScriptedDriverClient client,
        WoundClock? clock = null,
        HeldDriverObservation? status = null,
        HeldDiskFolderSight? sight = null)
        => DiskPlacing.Service(client, clock ?? new WoundClock(DateTimeOffset.UnixEpoch), status, Settings, sight);

    private static RecordingDisk Row(string name, bool inUse, bool isFixed = false, string? folder = null)
        => RecordingDisk.Rehydrate(
            new OutputRoot(name),
            folder is null ? null : new DiskFolder(folder),
            inUse,
            isFixed,
            Noon.AddDays(-1));

    private static RecordingDemand Starting()
        => new(TunerKind.Terrestrial, Noon, Noon.AddHours(1));

    private static DriverCall<IReadOnlyList<StorageRootDto>> Answering(params StorageRootDto[] roots)
        => DriverCall<IReadOnlyList<StorageRootDto>>.Reached(roots);

    private static StorageRootDto Named(string name, long free) => Room(free) with { Name = name };

    private static StorageRootDto Room(long free, bool writable = true)
        => new()
        {
            Name = "recorded",
            FreeBytes = free,
            TotalBytes = 100_000_000_000_000L,
            Writable = writable,
        };
}

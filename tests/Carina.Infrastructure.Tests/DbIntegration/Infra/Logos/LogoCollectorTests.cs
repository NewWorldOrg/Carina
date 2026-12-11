using Carina.Broadcast.Tables;
using Carina.BroadcastTestSupport;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Infrastructure.Driver;
using Carina.Infrastructure.Logos;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Logos;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class LogoCollectorTests(RepositoryDatabase database) : IAsyncLifetime
{
    private const int SomeServiceId = 1024;
    private const int SilentServiceId = 1025;
    private const int SomeLogoId = 261;
    private const int SomeTransportStreamId = 32737;
    private const int SomePictureType = 0x05;
    private const int AnotherPictureType = 0x03;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTime At = new(2026, 9, 5, 0, 0, 0, DateTimeKind.Utc);

    private static readonly int[] PhysicalChannels = [27, 28, 29];

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact]
    public async Task ALogoOnTheAirEndsUpKeptAndNamedByTheServiceThatUsesIt()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);

        await using ServiceProvider provider = Provider(network, Airing(network));
        await RunAsync(provider, async () => (await VisitsAsync(network)).Count > 0);

        StationLogo? kept = await LogoAsync(network);
        Assert.Equal(64, kept!.Width);
        Assert.Equal(36, kept.Height);
        Assert.Equal(new LogoId(SomeLogoId), (await ServiceAsync(network, SomeServiceId))!.LogoId);
    }

    [Fact]
    public async Task AStationThatBroadcastsNoPictureIsWrittenDownAsHavingNoneRatherThanLeftUnknown()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);

        await using ServiceProvider provider = Provider(network, Airing(network));
        await RunAsync(provider, async () => (await VisitsAsync(network)).Count > 0);

        BroadcastService? silent = await ServiceAsync(network, SilentServiceId);
        Assert.Null(silent!.LogoId);
        Assert.Equal(StationLogoDeclaration.NoPictureIsBroadcast, silent.LogoDeclaration);
    }

    [Fact]
    public async Task TheSweepAsksForTheTunerOnTheRungEverythingElseOutranks()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        ScriptedDriverClient driver = Airing(network);

        await using ServiceProvider provider = Provider(network, driver);
        await RunAsync(provider, async () => (await VisitsAsync(network)).Count > 0);

        Assert.Equal([SessionPurpose.Logo], driver.Purposes.Distinct());
    }

    [Fact]
    public async Task OneWakeWorksThroughEveryTransportThatIsDueRatherThanStoppingAfterTheFirst()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        ScriptedDriverClient driver = Airing(network, transports: 3);

        await using ServiceProvider provider = Provider(network, driver, transports: 3);
        await RunAsync(provider, async () => (await VisitsAsync(network)).Count is 3);

        Assert.Equal(
            [Tuned(27), Tuned(28), Tuned(29)],
            driver.Started);
    }

    [Fact]
    public async Task AWakeStopsOnceItsBudgetIsSpentAndLeavesTheRestDueForTheNextOne()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        byte[] airing = OnTheAir(network);
        PacedStream held = PacedStream.InChunksOf(airing, airing.Length);
        HandTurnedClock clock = new(At);
        ScriptedDriverClient driver = Airing(network, transports: 2);

        driver.Script(Tuned(27), new ChannelScript { Paced = () => held });

        await using ServiceProvider provider = Provider(network, driver, transports: 2, clock: clock);
        LogoCollector collector = CollectorIn(provider);
        using var stopping = new CancellationTokenSource();

        await collector.StartAsync(stopping.Token);
        held.AwaitParkedBefore(1);
        clock.Turn(TimeSpan.FromMinutes(45));
        held.Allow(2);
        await SettledAsync(async () => (await VisitsAsync(network)).Count > 0);
        await Task.Delay(TimeSpan.FromMilliseconds(400), Cancel);
        await stopping.CancelAsync();
        await collector.StopAsync(Cancel);

        Assert.Equal([Tuned(27)], driver.Started);
        LogoVisit only = Assert.Single(await VisitsAsync(network));
        Assert.Equal(new TransportStreamId(SomeTransportStreamId), only.TransportStreamId);
    }

    [Fact]
    public async Task AWakeThatFindsEveryTransportCollectedRecentlyAsksForNoTunerAtAll()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        await CollectedAsync(network, SomeTransportStreamId, At);
        await CollectedAsync(network, SomeTransportStreamId + 1, At);
        ScriptedDriverClient driver = Airing(network, transports: 2);

        await using ServiceProvider provider = Provider(
            network,
            driver,
            transports: 2,
            clock: new HandTurnedClock(At));
        await SettleAsync(provider);

        Assert.Empty(driver.Purposes);
        Assert.Equal(2, (await VisitsAsync(network)).Count);
    }

    [Fact]
    public async Task AVisitTakenOffTheTunerKeepsWhatItGatheredAndStaysDueForTheNextWake()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        byte[] airing = OnTheAir(network, AnotherPictureType);
        PacedStream held = PacedStream.InChunksOf(airing, airing.Length);
        var signals = new DriverSignalRelay(NullLogger<DriverSignalRelay>.Instance);
        ScriptedDriverClient driver = Airing(network);

        driver.Script(Tuned(27), new ChannelScript { Paced = () => held });

        await using ServiceProvider provider = Provider(network, driver, signals: signals);
        LogoCollector collector = CollectorIn(provider);
        using var stopping = new CancellationTokenSource();

        await collector.StartAsync(stopping.Token);
        held.AwaitParkedBefore(1);
        held.Allow(1);
        held.AwaitParkedBefore(2);
        signals.Publish(DriverClientSignals.InstanceChanged);
        await SettledAsync(async () => (await VisitsAsync(network)).Count > 0);
        await stopping.CancelAsync();
        await collector.StopAsync(Cancel);

        LogoVisit cut = Assert.Single(await VisitsAsync(network));
        Assert.Equal(LogoVisitOutcome.Interrupted, cut.Outcome);
        Assert.NotNull(await LogoAsync(network));
        Assert.Equal(cut.LastAttemptedAt, cut.DueAt(new LogoSweepSettings()));
    }

    [Fact]
    public async Task ATunerNobodyCanSpareLeavesNoVisitBehindSoTheSweepTriesAgainRatherThanWaitingOut()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        ScriptedDriverClient driver = Airing(network, transports: 2);
        driver.BusyRefusalsRemaining = 1000;

        await using ServiceProvider provider = Provider(network, driver, transports: 2);
        await SettleAsync(provider);

        Assert.Equal([SessionPurpose.Logo], driver.Purposes);
        Assert.Empty(driver.Started);
        Assert.Empty(await VisitsAsync(network));
        Assert.Null(await LogoAsync(network));
    }

    [Fact]
    public async Task CollectingLogosCanBeTurnedOffAndThenNoTunerIsAskedForAtAll()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        ScriptedDriverClient driver = Airing(network);

        await using ServiceProvider provider = Provider(
            network,
            driver,
            settings: new LogoSweepSettings { Collects = false });
        await SettleAsync(provider);

        Assert.Empty(driver.Started);
    }

    [Fact]
    public async Task AVisitThatCollectedSomethingIsWrittenDownSoTheNextSweepGoesElsewhere()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);

        await using ServiceProvider provider = Provider(network, Airing(network));
        await RunAsync(provider, async () => (await VisitsAsync(network)).Count > 0);

        LogoVisit visit = Assert.Single(await VisitsAsync(network));
        Assert.Equal(LogoVisitOutcome.Collected, visit.Outcome);
        Assert.NotNull(visit.LastCollectedAt);
    }

    [Fact(DisplayName = "a transport that will not lock is a warning with the reason once, quiet while it lasts, and a warning again after it was collected")]
    public async Task ATransportThatWillNotLockIsAWarningOnceAndAgainOnlyAfterItWasCollected()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        var settings = new LogoSweepSettings();
        BroadcastStream transport = Streams(network, 1)[0];

        driver.Script(Tuned(27), new ChannelScript
        {
            State = SessionState.Failed,
            FailureTitle = SessionRefusalTitles.NoLock,
            FailureCause = "the tuner never locked",
        });

        await using ServiceProvider provider = Provider(network, driver, settings: settings, log: lines);

        await WalkedAsync(provider, transport);
        await WalkedAsync(provider, transport);

        WrittenLine[] swept = [.. lines.Starting("A logo sweep of")];

        Assert.Equal([LogLevel.Warning, LogLevel.Debug], swept.Select(line => line.Level));
        Assert.Equal(network, swept[0].Value("NetworkId"));
        Assert.Equal(SomeTransportStreamId, swept[0].Value("TransportStreamId"));
        Assert.Equal(LogoVisitOutcome.NoLock, swept[0].Value("Outcome"));
        Assert.Equal("the tuner never locked", swept[0].Value("Reason"));
        Assert.Equal(settings.BeforeRetrying, swept[0].Value("Retry"));
        Assert.Equal(LogoVisitOutcome.NoLock, Assert.Single(await VisitsAsync(network)).Outcome);

        driver.Script(Tuned(27), new ChannelScript { Bytes = OnTheAir(network) });
        await WalkedAsync(provider, transport);

        Assert.Equal(LogLevel.Information, lines.Starting("A logo sweep of")[^1].Level);

        driver.Script(Tuned(27), ChannelScript.NoLock() with { State = SessionState.Failed });
        await WalkedAsync(provider, transport);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Debug, LogLevel.Information, LogLevel.Warning],
            lines.Starting("A logo sweep of").Select(line => line.Level));
    }

    [Fact(DisplayName = "a visit whose stream tears is a warning that carries the exception and is tried again on the next sweep")]
    public async Task AVisitWhoseStreamTearsIsAWarningThatCarriesTheException()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        var settings = new LogoSweepSettings();

        driver.Script(Tuned(27), new ChannelScript { Paced = PacedStream.Torn });

        await using ServiceProvider provider = Provider(network, driver, settings: settings, log: lines);

        await WalkedAsync(provider, Streams(network, 1)[0]);

        WrittenLine torn = Assert.Single(lines.Starting("A logo sweep of"));

        Assert.Equal(LogLevel.Warning, torn.Level);
        Assert.IsType<IOException>(torn.Thrown);
        Assert.Equal(LogoVisitOutcome.Interrupted, torn.Value("Outcome"));
        Assert.Equal("the stream broke off while it was read", torn.Value("Reason"));
        Assert.Equal(settings.BetweenSweeps, torn.Value("Retry"));
    }

    [Fact(DisplayName = "a visit that is broken off for another reason than before is a warning anew that carries the new reason")]
    public async Task AVisitBrokenOffForAnotherReasonThanBeforeIsAWarningAnew()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        BroadcastStream transport = Streams(network, 1)[0];

        driver.Script(Tuned(27), new ChannelScript { Paced = PacedStream.Torn });

        await using ServiceProvider provider = Provider(network, driver, log: lines);

        await WalkedAsync(provider, transport);
        await WalkedAsync(provider, transport);

        driver.Script(Tuned(27), ChannelScript.NoLock() with { State = SessionState.Failed });

        await WalkedAsync(provider, transport);
        await WalkedAsync(provider, transport);

        WrittenLine[] swept = [.. lines.Starting("A logo sweep of")];

        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Warning, LogLevel.Debug], swept.Select(line => line.Level));
        Assert.Equal(
            [LogoVisitOutcome.Interrupted, LogoVisitOutcome.Interrupted, LogoVisitOutcome.NoLock, LogoVisitOutcome.NoLock],
            swept.Select(line => line.Value("Outcome")));
        Assert.IsType<IOException>(swept[0].Thrown);
        Assert.Null(swept[2].Thrown);
    }

    [Fact(DisplayName = "a logo visit the driver could not be reached to start stops the sweep there with one warning that carries what was thrown, and the sweep after the driver starts a visit again says so once")]
    public async Task ALogoVisitTheDriverCouldNotBeReachedToStartStopsTheSweepThere()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        ScriptedDriverClient driver = Airing(network, transports: 3);
        WrittenLines lines = new();
        HttpRequestException unreachable = new("the connection was refused");
        IReadOnlyList<BroadcastStream> transports = Streams(network, 3);

        driver.UnreachableFrom = "The driver did not answer within 5 seconds.";
        driver.UnreachableCause = unreachable;

        await using ServiceProvider provider = Provider(network, driver, transports: 3, log: lines);

        LogoRoundResult walked = await SweptAsync(provider, transports);
        await SweptAsync(provider, transports);
        driver.UnreachableFrom = null;
        await SweptAsync(provider, transports);

        WrittenLine[] stops = [.. lines.Starting("The driver could not be reached to start a logo visit")];

        Assert.Equal(new LogoRoundResult(2, 1), walked);
        Assert.Equal([LogLevel.Warning, LogLevel.Debug], stops.Select(line => line.Level));
        Assert.Same(unreachable, stops[0].Thrown);
        Assert.Equal(SomeTransportStreamId + 1, stops[0].Value("TransportStreamId"));
        Assert.Equal("The driver did not answer within 5 seconds", stops[0].Value("Reason"));
        Assert.Contains("this logo sweep stops here", stops[0].Text, StringComparison.Ordinal);
        Assert.Equal(LogLevel.Information, Assert.Single(lines.Saying(LogoRound.WalksGoOn)).Level);
        Assert.DoesNotContain(lines.Starting("A logo sweep of"), line => line.Level >= LogLevel.Warning);
    }

    [Fact(DisplayName = "a visit that came to nothing says why before it is written down, so a store that fails then does not take the reason with it")]
    public async Task AVisitThatCameToNothingSaysWhyEvenWhenWritingItDownFails()
    {
        int network = BroadcastIds.NextNetwork();
        await SeedAsync(network, SomeServiceId, SilentServiceId);
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();

        driver.Script(Tuned(27), new ChannelScript
        {
            State = SessionState.Failed,
            FailureTitle = SessionRefusalTitles.NoLock,
            FailureCause = "the tuner never locked",
        });

        await using ServiceProvider provider = Provider(network, driver, log: lines, visits: new VisitsThatCannotBeWrittenDown());

        await Assert.ThrowsAsync<InvalidOperationException>(() => WalkedAsync(provider, Streams(network, 1)[0]));

        WrittenLine swept = Assert.Single(lines.Starting("A logo sweep of"));

        Assert.Equal(LogLevel.Warning, swept.Level);
        Assert.Equal(LogoVisitOutcome.NoLock, swept.Value("Outcome"));
        Assert.Equal("the tuner never locked", swept.Value("Reason"));
        Assert.Equal(0, swept.Value("Pictures"));
    }

    [Fact(DisplayName = "a logo sweep that fails is one error with the exception")]
    public async Task ALogoSweepThatFailsIsOneErrorWithTheException()
    {
        int network = BroadcastIds.NextNetwork();
        var lines = new WrittenLines();

        await using ServiceProvider provider = Provider(
            network,
            new ScriptedDriverClient(),
            log: lines,
            directory: new TransportsThatCannotBeListed());
        await SettleAsync(provider);

        WrittenLine failed = Assert.Single(lines.Starting("A logo sweep failed"));

        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.IsType<InvalidOperationException>(failed.Thrown);
    }

    private static async Task<LogoRoundResult> SweptAsync(ServiceProvider provider, IReadOnlyList<BroadcastStream> due)
    {
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<LogoRound>().WalkAsync(due, Cancel, Cancel);
    }

    private static async Task WalkedAsync(ServiceProvider provider, BroadcastStream transport)
    {
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<LogoRound>().WalkAsync([transport], Cancel, Cancel);
    }

    private static TuningParameters Tuned(int physicalChannel) => TuningParameters.Terrestrial(physicalChannel);

    private static LogoCollector CollectorIn(ServiceProvider provider)
        => provider.GetServices<IHostedService>().OfType<LogoCollector>().Single();

    private static async Task RunAsync(ServiceProvider provider, Func<Task<bool>> settled)
    {
        LogoCollector collector = CollectorIn(provider);
        using var stopping = new CancellationTokenSource();

        await collector.StartAsync(stopping.Token);
        await SettledAsync(settled);
        await stopping.CancelAsync();
        await collector.StopAsync(Cancel);

        Assert.True(await settled(), "the logo sweep never wrote down what it collected");
    }

    private static async Task SettledAsync(Func<Task<bool>> settled)
    {
        for (int attempt = 0; attempt < 200 && !await settled(); attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), Cancel);
        }
    }

    private static async Task SettleAsync(ServiceProvider provider)
    {
        LogoCollector collector = CollectorIn(provider);
        using var stopping = new CancellationTokenSource();

        await collector.StartAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(400), Cancel);
        await stopping.CancelAsync();
        await collector.StopAsync(Cancel);
    }

    private async Task SeedAsync(int network, params int[] services)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IBroadcastServiceRepository repository = scope.ServiceProvider.GetRequiredService<IBroadcastServiceRepository>();

        foreach (int service in services)
        {
            await repository.AddAsync(
                BroadcastService.Discover(
                    new NetworkId(network),
                    new ServiceId(service),
                    "Fixture Service",
                    ServiceCategory.Television,
                    At),
                Cancel);
        }
    }

    private async Task CollectedAsync(int network, int transportStreamId, DateTime at)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<ILogoVisitRepository>().RecordAsync(
            new NetworkId(network),
            new TransportStreamId(transportStreamId),
            LogoVisitOutcome.Collected,
            at,
            Cancel);
    }

    private async Task<StationLogo?> LogoAsync(int network)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IStationLogoRepository>()
            .FindAsync(new NetworkId(network), new LogoId(SomeLogoId), Cancel);
    }

    private async Task<BroadcastService?> ServiceAsync(int network, int service)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IBroadcastServiceRepository>()
            .FindAsync(new NetworkId(network), new ServiceId(service), Cancel);
    }

    private async Task<IReadOnlyList<LogoVisit>> VisitsAsync(int network)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IReadOnlyList<LogoVisit> visits = await scope.ServiceProvider.GetRequiredService<ILogoVisitRepository>().ListAsync(Cancel);

        return [.. visits.Where(visit => visit.NetworkId.Value == network)];
    }

    private ServiceProvider Provider(
        int network,
        ScriptedDriverClient driver,
        int transports = 1,
        LogoSweepSettings? settings = null,
        TimeProvider? clock = null,
        IDriverSignals? signals = null,
        ILoggerProvider? log = null,
        IBroadcastStreamDirectory? directory = null,
        ILogoVisitRepository? visits = null)
    {
        IBroadcastStreamDirectory offered = directory ?? new OfferedTransports(Streams(network, transports));

        return database.Infrastructure(replace =>
        {
            if (log is not null)
            {
                replace.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Debug));
                replace.AddSingleton(log);
            }

            if (visits is not null)
            {
                replace.AddSingleton(visits);
            }

            replace.AddSingleton(offered);
            replace.AddSingleton<IDriverClient>(driver);
            replace.AddSingleton(signals ?? new DriverSignalRelay(NullLogger<DriverSignalRelay>.Instance));
            replace.AddSingleton(settings ?? new LogoSweepSettings());
            replace.AddSingleton(clock ?? TimeProvider.System);
        });
    }

    private static IReadOnlyList<BroadcastStream> Streams(int network, int transports)
        => [.. Enumerable.Range(0, transports).Select(at => new BroadcastStream(
            new NetworkId(network),
            new TransportStreamId(SomeTransportStreamId + at),
            Tuned(PhysicalChannels[at]),
            [new ServiceId(SomeServiceId), new ServiceId(SilentServiceId)]))];

    private static ScriptedDriverClient Airing(int network, int transports = 1)
    {
        var driver = new ScriptedDriverClient();

        foreach (int physicalChannel in PhysicalChannels.Take(transports))
        {
            driver.Script(Tuned(physicalChannel), new ChannelScript { Bytes = OnTheAir(network) });
        }

        return driver;
    }

    private static byte[] OnTheAir(int network, int pictureType = SomePictureType)
    {
        var stream = new List<byte>();

        stream.AddRange(new TransportStreamWriter(CommonDataTable.Pid)
            .Sections(new SectionWriter
            {
                TableId = CommonDataTable.TableId,
                TableIdExtension = 1,
                Body = new CdtWriter
                {
                    OriginalNetworkId = network,
                    DataModule = CdtWriter.LogoModule(
                        pictureType,
                        SomeLogoId,
                        3,
                        new LogoPngWriter { Width = 64, Height = 36 }.ToBytes()),
                }.ToBody(),
            }.ToBytes())
            .Bytes);

        stream.AddRange(new TransportStreamWriter(ServiceDescriptionTable.Pid)
            .Sections(new SectionWriter
            {
                TableId = ServiceDescriptionTable.ActualStreamTableId,
                TableIdExtension = SomeTransportStreamId,
                Body = new SdtWriter
                {
                    OriginalNetworkId = network,
                    Services =
                    [
                        SdtWriter.Service(SomeServiceId, SiDescriptorWriter.LogoNamedOnly(SomeLogoId)),
                        SdtWriter.Service(SilentServiceId, SiDescriptorWriter.LogoAsACharacterString([])),
                    ],
                }.ToBody(),
            }.ToBytes())
            .Bytes);

        return stream.ToArray();
    }

    private sealed class VisitsThatCannotBeWrittenDown : ILogoVisitRepository
    {
        public Task<IReadOnlyList<LogoVisit>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<LogoVisit>>([]);

        public Task RecordAsync(
            NetworkId networkId,
            TransportStreamId transportStreamId,
            LogoVisitOutcome outcome,
            DateTime at,
            CancellationToken cancellationToken)
            => throw new InvalidOperationException("The visit could not be written down.");
    }

    private sealed class TransportsThatCannotBeListed : IBroadcastStreamDirectory
    {
        public Task<IReadOnlyList<BroadcastStream>> ListAsync(CancellationToken cancellationToken)
            => throw new InvalidOperationException("The transports could not be listed.");

        public Task<IReadOnlyList<IntendedStream>> ListIntendedAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<IntendedStream>>([]);
    }

    private sealed class OfferedTransports(IReadOnlyList<BroadcastStream> streams) : IBroadcastStreamDirectory
    {
        public Task<IReadOnlyList<BroadcastStream>> ListAsync(CancellationToken cancellationToken)
            => Task.FromResult(streams);

        public Task<IReadOnlyList<IntendedStream>> ListIntendedAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}

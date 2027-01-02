using System.Collections.Concurrent;

using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Driver;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Driver;

[Trait("Category", "Unit")]
public sealed class DriverConnectionSupervisorTests
{
    private static readonly TimeSpan DrainPoll = TimeSpan.FromSeconds(1);

    private sealed class HurriedClock : TimeProvider
    {
        private readonly ConcurrentQueue<TimeSpan> waits = new();

        public IReadOnlyCollection<TimeSpan> Waits => waits;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
            => new Hurried(this, base.CreateTimer(callback, state, Remember(dueTime), period));

        private TimeSpan Remember(TimeSpan dueTime)
        {
            if (dueTime <= TimeSpan.Zero)
            {
                return dueTime;
            }

            waits.Enqueue(dueTime);

            return TimeSpan.Zero;
        }

        private sealed class Hurried(HurriedClock clock, ITimer inner) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
                => inner.Change(clock.Remember(dueTime), period);

            public void Dispose() => inner.Dispose();

            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(string socketPath, DriverIpcClient client, DriverConnectionSupervisor supervisor)
        {
            SocketPath = socketPath;
            Client = client;
            Supervisor = supervisor;
        }

        public string SocketPath { get; }

        public DriverIpcClient Client { get; }

        public DriverConnectionSupervisor Supervisor { get; }

        public DriverConnectionMonitor Monitor { get; private init; } = null!;

        public DriverSignalRelay Signals { get; private init; } = null!;

        public RecordingResyncHook Hook { get; private init; } = null!;

        public static async Task<Harness> StartAsync(
            string? socketPath = null,
            string[]? expectedCapabilities = null,
            Exception? resyncFailure = null,
            TimeProvider? clock = null,
            WrittenLines? log = null)
        {
            socketPath ??= NewSocketPath();

            var client = new DriverIpcClient(
                Options.Create(new DriverOptions { SocketPath = socketPath }),
                NullLogger<DriverIpcClient>.Instance,
                new HeardDiskAnswers());
            var monitor = new DriverConnectionMonitor();
            var signals = new DriverSignalRelay(NullLogger<DriverSignalRelay>.Instance);
            var hook = new RecordingResyncHook { Failure = resyncFailure };
            var settings = new DriverSupervisionSettings(
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(200),
                expectedCapabilities ?? ["recording", "live"],
                () => 1.0)
            {
                DrainPoll = DrainPoll,
            };

            var supervisor = new DriverConnectionSupervisor(
                client,
                monitor,
                signals,
                hook,
                settings,
                clock ?? TimeProvider.System,
                log?.For<DriverConnectionSupervisor>() ?? NullLogger<DriverConnectionSupervisor>.Instance);

            var harness = new Harness(socketPath, client, supervisor)
            {
                Monitor = monitor,
                Signals = signals,
                Hook = hook,
            };

            await supervisor.StartAsync(CancellationToken.None);

            return harness;
        }

        public async ValueTask DisposeAsync()
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await Supervisor.StopAsync(patience.Token);
            Supervisor.Dispose();
            Client.Dispose();
        }
    }

    private static string NewSocketPath()
        => Path.Combine(
            Directory.CreateTempSubdirectory("carina-supervisor-").FullName,
            "driver.sock");

    [Fact]
    public async Task ConnectsAndSurfacesTheHelloAndReadopts()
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
        ];

        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the supervisor connects");
        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the readoption");

        Assert.Equal("instance-a", harness.Monitor.Current.Hello?.InstanceId);
        Assert.Empty(harness.Monitor.Current.MissingCapabilities);
        Assert.Equal(1, harness.Hook.CallCount);
        Assert.Equal("rec-1", Assert.Single(harness.Hook.LastSessions!).SessionId.Value);
    }

    [Fact]
    public async Task StartsDegradedWithoutADriverAndNeverThrows()
    {
        await using Harness harness = await Harness.StartAsync();

        await Task.Delay(200);

        Assert.Equal(DriverConnection.NotConnected, harness.Monitor.Current.Connection);
        Assert.Equal(0, harness.Hook.CallCount);
    }

    [Fact]
    public async Task ALostDriverFlipsToNotConnectedWithoutCrashing()
    {
        string socketPath = NewSocketPath();
        FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the supervisor connects");

        await driver.DisposeAsync();

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");
    }

    [Fact]
    public async Task ANewInstanceOnReconnectTriggersReadoption()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");

        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-b"));
        second.Sessions =
        [
            new SessionSnapshot(
                SessionId.Parse("rec-2"),
                SessionPurpose.Recording,
                "fake-satellite",
                SessionState.Stopping,
                DateTimeOffset.UtcNow),
        ];

        await Eventually.Happens(() => harness.Hook.CallCount == 2, "the re-adoption");

        Assert.Equal("rec-2", Assert.Single(harness.Hook.LastSessions!).SessionId.Value);
        Assert.Equal("instance-b", harness.Monitor.Current.Hello?.InstanceId);
    }

    [Fact]
    public async Task TheSameInstanceOnReconnectDoesNotReadoptAgain()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");

        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the reconnection");

        Assert.Equal(1, harness.Hook.CallCount);
    }

    [Fact]
    public async Task ADrainingSignalFlipsTheConnectionState()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        var received = new ConcurrentQueue<string>();
        using IDisposable subscription = harness.Signals.Subscribe(received.Enqueue);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the supervisor connects");
        await Eventually.Happens(() => driver.ListenerCount > 0, "the event feed is subscribed");

        driver.Signal("draining");

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Draining,
            "the draining flip");
        await Eventually.Happens(
            () => received.Contains("draining"),
            "the draining signal reaches subscribers");

        Assert.NotNull(harness.Monitor.Current.Hello);
    }

    [Fact]
    public async Task AHelloAlreadyDrainingReportsDraining()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", draining: true));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Draining,
            "the draining hello is surfaced");
    }

    [Fact]
    public async Task SignalsReachSubscribersAndUnknownNamesAreIgnored()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        var received = new ConcurrentQueue<string>();
        using IDisposable subscription = harness.Signals.Subscribe(received.Enqueue);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the supervisor connects");
        await Eventually.Happens(() => driver.ListenerCount > 0, "the event feed is subscribed");

        driver.Signal("somethingFromTheFuture");
        driver.Signal("tuners");
        driver.Signal("sessions");

        await Eventually.Happens(
            () => received.Contains("sessions"),
            "the signals arrive");

        Assert.Equal(["tuners", "sessions"], [.. received]);
    }

    [Fact]
    public async Task EveryNameTheContractFixesReachesSubscribers()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        var received = new ConcurrentQueue<string>();
        using IDisposable subscription = harness.Signals.Subscribe(received.Enqueue);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the supervisor connects");
        await Eventually.Happens(() => driver.ListenerCount > 0, "the event feed is subscribed");

        foreach (string name in DriverEvents.All)
        {
            driver.Signal(name);
        }

        await Eventually.Happens(
            () => received.Count == DriverEvents.All.Count,
            "the signals arrive");

        Assert.Equal(DriverEvents.All, [.. received]);
    }

    [Fact]
    public async Task AReconnectToADifferentInstanceIsAnnouncedToSubscribers()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");

        var received = new ConcurrentQueue<string>();
        using IDisposable subscription = harness.Signals.Subscribe(received.Enqueue);

        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-b"));

        await Eventually.Happens(
            () => received.Contains(DriverClientSignals.InstanceChanged),
            "the instance change is announced");
    }

    [Fact]
    public async Task TheFirstAdoptionIsNotAnnouncedAsAnInstanceChange()
    {
        string socketPath = NewSocketPath();
        await using Harness harness = await Harness.StartAsync(socketPath);

        var received = new ConcurrentQueue<string>();
        using IDisposable subscription = harness.Signals.Subscribe(received.Enqueue);

        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");

        Assert.DoesNotContain(DriverClientSignals.InstanceChanged, received);
    }

    [Fact]
    public async Task AReconnectToTheSameInstanceIsNotAnnouncedAsAnInstanceChange()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");

        var received = new ConcurrentQueue<string>();
        using IDisposable subscription = harness.Signals.Subscribe(received.Enqueue);

        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the reconnection");

        await Task.Delay(200);

        Assert.DoesNotContain(DriverClientSignals.InstanceChanged, received);
        Assert.Equal(1, harness.Hook.CallCount);
    }

    [Fact]
    public async Task AMissingCapabilityIsSurfacedAsDegradation()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: ["recording"]));
        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the supervisor connects");

        Assert.Equal(["live"], harness.Monitor.Current.MissingCapabilities);
        Assert.True(harness.Monitor.Current.DriverUpdateRequired);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(503)]
    public async Task ADriverThatRefusesItsSessionListStaysConnected(int status)
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.RefusalsByPath[DriverEndpoints.Sessions] = new FakeDriver.Refusal(
            status,
            new DriverProblem("sessionsUnavailable", ["The session list is not being served."]));

        await using Harness harness = await Harness.StartAsync(socketPath);

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the driver that answers its hello is reported as connected");

        await Task.Delay(200);

        Assert.Equal(DriverConnection.Connected, harness.Monitor.Current.Connection);
        Assert.Equal("instance-a", harness.Monitor.Current.Hello?.InstanceId);
        Assert.Equal(0, harness.Hook.CallCount);
    }

    [Fact]
    public async Task AFailingResyncHookIsNotReportedAsAMissingDriver()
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
        ];

        await using Harness harness = await Harness.StartAsync(
            socketPath,
            resyncFailure: new InvalidOperationException("The recording store is unavailable."));

        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.Connected,
            "the driver stays connected while readoption fails");

        await Task.Delay(200);

        Assert.Equal(DriverConnection.Connected, harness.Monitor.Current.Connection);
        Assert.NotNull(harness.Monitor.Current.Hello);
        Assert.Equal(0, harness.Hook.CallCount);

        harness.Hook.Failure = null;

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the readoption retries and succeeds");

        Assert.Equal(DriverConnection.Connected, harness.Monitor.Current.Connection);
    }

    [Fact]
    public async Task ADrainingDriverIsPolledOnItsOwnCadenceAndItsFeedIsLeftAlone()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", draining: true));
        driver.RefusalsByPath[DriverEndpoints.Events] = new FakeDriver.Refusal(
            503,
            new DriverProblem("draining", ["The driver is shutting down and sends no further events."]));

        var clock = new HurriedClock();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        Assert.Equal(0, driver.RequestsFor(DriverEndpoints.Events));
        Assert.All(clock.Waits.Take(5), wait => Assert.Equal(DrainPoll, wait));
    }

    [Fact]
    public async Task ARefusedEventFeedBacksOffInsteadOfRestartingAtTheFirstDelay()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.RefusalsByPath[DriverEndpoints.Events] = new FakeDriver.Refusal(
            429,
            new DriverProblem("tooManyListeners", ["This driver carries 1 event listener at a time."]));

        var clock = new HurriedClock();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        Assert.Equal([20d, 40, 80, 160, 200], MillisecondsOf(clock.Waits, 5));
        Assert.Equal(DriverConnection.Connected, harness.Monitor.Current.Connection);
    }

    [Fact]
    public async Task AnEventFeedThatIsDroppedAtOnceBacksOffInsteadOfRestarting()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a"));
        driver.DropEventFeed = true;

        var clock = new HurriedClock();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        Assert.Equal([20d, 40, 80, 160, 200], MillisecondsOf(clock.Waits, 5));
    }

    [Fact]
    public async Task TheFirstAnswerIsWrittenDownWithTheInstanceAndTheProtocolItSpeaks()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, log: log);

        await Eventually.Happens(() => driver.ListenerCount > 0, "the event feed is subscribed");

        WrittenLine answered = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Information, answered.Level);
        Assert.StartsWith("The driver answers:", answered.Text, StringComparison.Ordinal);
        Assert.Equal("instance-a", answered.Value("Instance"));
        Assert.Equal(DriverProtocol.Version, answered.Value("Protocol"));
    }

    [Fact]
    public async Task ADriverThatHasNeverAnsweredIsAWarningOnceCarryingTheExceptionHoweverOftenItIsAsked()
    {
        var clock = new HurriedClock();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        WrittenLine silent = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, silent.Level);
        Assert.StartsWith("The driver has not answered since this app started", silent.Text, StringComparison.Ordinal);
        Assert.NotNull(silent.Thrown);
        Assert.Contains("socket could not be reached", silent.Only("Reason"), StringComparison.Ordinal);
        Assert.True(log.At(LogLevel.Debug).Count >= 4);
    }

    [Fact]
    public async Task ADriverThatStopsAnsweringAndAnswersAgainIsWrittenDownOnceEachWay()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, log: log);

        await Eventually.Happens(() => first.ListenerCount > 0, "the event feed is subscribed");
        await first.DisposeAsync();
        await Eventually.Happens(
            () => log.Starting("The driver stopped answering").Count >= 1,
            "the loss is written down");
        await Task.Delay(200);

        await using FakeDriver second = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));

        await Eventually.Happens(
            () => log.Starting("The driver answers again").Count >= 1,
            "the return is written down");

        WrittenLine lost = Assert.Single(log.Starting("The driver stopped answering"));
        WrittenLine back = Assert.Single(log.Starting("The driver answers again"));

        Assert.Equal(LogLevel.Warning, lost.Level);
        Assert.NotNull(lost.Thrown);
        Assert.Equal(LogLevel.Information, back.Level);
        Assert.Equal("instance-a", back.Value("Instance"));
        Assert.IsType<double>(back.Value("Seconds"));
        Assert.Equal(LogLevel.Information, Assert.Single(log.Starting("The driver's event feed ended")).Level);
        Assert.Empty(log.Starting("The driver was started anew"));
    }

    [Fact]
    public async Task ADriverThatComesBackAsAnotherInstanceIsSaidToHaveBeenStartedAnew()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, log: log);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");
        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-b"));

        await Eventually.Happens(() => harness.Hook.CallCount == 2, "the re-adoption");

        WrittenLine anew = Assert.Single(log.Starting("The driver was started anew"));

        Assert.Equal(LogLevel.Information, anew.Level);
        Assert.Equal("instance-b", anew.Value("Instance"));
        Assert.Equal("instance-a", anew.Value("Previous"));
    }

    [Fact]
    public async Task AMissingCapabilityIsAWarningOnceThatNamesIt()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: ["recording"]));
        driver.DropEventFeed = true;
        var clock = new HurriedClock();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        WrittenLine lacking = Assert.Single(log.At(LogLevel.Warning));

        Assert.Equal("live", lacking.Value("Missing"));
    }

    [Fact(DisplayName = "a driver lacking a capability that is replaced by one answering with all of them is written down as answering with every capability")]
    public async Task ADriverLackingACapabilityThatIsReplacedByOneWithAllOfThemIsSaidToAnswerWithEveryCapability()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: ["recording"]));
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, log: log);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");
        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-b"));

        await Eventually.Happens(() => harness.Hook.CallCount == 2, "the re-adoption");
        await Eventually.Happens(
            () => log.Starting("The driver now answers with every capability").Count >= 1,
            "the capabilities are said to be whole again");

        WrittenLine lacking = Assert.Single(log.Starting("The driver answers without capabilities"));
        WrittenLine whole = Assert.Single(log.Starting("The driver now answers with every capability"));

        Assert.Equal(LogLevel.Warning, lacking.Level);
        Assert.Equal("live", lacking.Value("Missing"));
        Assert.Equal(LogLevel.Information, whole.Level);
        Assert.Null(whole.Thrown);
    }

    [Fact(DisplayName = "a driver lacking a capability that is replaced by one lacking the same is not warned about a second time")]
    public async Task ADriverReplacedByOneLackingTheSameCapabilityIsNotWarnedAboutASecondTime()
    {
        string socketPath = NewSocketPath();
        FakeDriver first = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", capabilities: ["recording"]));
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, log: log);

        await Eventually.Happens(() => harness.Hook.CallCount == 1, "the first adoption");
        await first.DisposeAsync();
        await Eventually.Happens(
            () => harness.Monitor.Current.Connection is DriverConnection.NotConnected,
            "the loss is noticed");

        await using FakeDriver second = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-b", capabilities: ["recording"]));

        await Eventually.Happens(() => harness.Hook.CallCount == 2, "the re-adoption");

        Assert.Single(log.Starting("The driver answers without capabilities"));
        Assert.Empty(log.Starting("The driver now answers with every capability"));
    }

    [Fact]
    public async Task ADrainingDriverIsWrittenDownOnceHoweverOftenItIsPolled()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(
            socketPath,
            FakeDriver.HelloFor("instance-a", draining: true));
        var clock = new HurriedClock();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        Assert.Equal(LogLevel.Information, Assert.Single(log.Starting("The driver says it is draining")).Level);
    }

    [Fact]
    public async Task ADrainingSignalOnTheFeedIsWrittenDown()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, log: log);

        await Eventually.Happens(() => driver.ListenerCount > 0, "the event feed is subscribed");

        driver.Signal("draining");

        await Eventually.Happens(
            () => log.Starting("The driver says it is draining").Count >= 1,
            "the draining is written down");
    }

    [Fact]
    public async Task ARefusedSessionListIsAWarningOnceThatNamesWhatTheDriverSaid()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        driver.RefusalsByPath[DriverEndpoints.Sessions] = new FakeDriver.Refusal(
            503,
            new DriverProblem("sessionsUnavailable", ["The session list is not being served."]));
        var clock = new HurriedClock();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        WrittenLine refused = Assert.Single(log.At(LogLevel.Warning));

        Assert.Equal("sessionsUnavailable", refused.Value("Problem"));
        Assert.True(log.Starting("The driver refused its session list").Count >= 4);
    }

    [Fact]
    public async Task ARefusedEventFeedIsAWarningOnceThatNamesWhatTheDriverSaid()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        driver.RefusalsByPath[DriverEndpoints.Events] = new FakeDriver.Refusal(
            429,
            new DriverProblem("tooManyListeners", ["This driver carries 1 event listener at a time."]));
        var clock = new HurriedClock();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        WrittenLine refused = Assert.Single(log.At(LogLevel.Warning));

        Assert.Equal("tooManyListeners", refused.Value("Problem"));
        Assert.True(log.Starting("The driver refused its event feed").Count >= 4);
    }

    [Fact]
    public async Task AnEventFeedThatKeepsDroppingAtOnceIsWrittenDownOnce()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        driver.DropEventFeed = true;
        var clock = new HurriedClock();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        Assert.Single(log.Kept, line => line.Text.StartsWith("The driver's event feed ended", StringComparison.Ordinal));
        Assert.True(log.Starting("The driver's event feed ended").Count >= 4);
    }

    [Fact(DisplayName = "an event feed that breaks while the driver still answers is information that carries what broke it, once while it keeps breaking at once")]
    public async Task AnEventFeedThatBreaksWhileTheDriverStillAnswersIsInformation()
    {
        string socketPath = NewSocketPath();
        await using FakeDriver driver = await FakeDriver.StartAsync(socketPath, FakeDriver.HelloFor("instance-a"));
        driver.DropEventFeed = true;
        driver.BreakEventFeed = true;
        HurriedClock clock = new();
        WrittenLines log = new();
        await using Harness harness = await Harness.StartAsync(socketPath, clock: clock, log: log);

        await Eventually.Happens(() => clock.Waits.Count >= 5, "five supervision rounds");

        WrittenLine broke = Assert.Single(
            log.Kept,
            line => line.Text.StartsWith("The driver's event feed ended", StringComparison.Ordinal));

        Assert.Equal(LogLevel.Information, broke.Level);
        Assert.NotNull(broke.Thrown);
        Assert.Empty(log.At(LogLevel.Warning));
    }

    [Fact]
    public async Task AFailureNothingAllowedForIsAnErrorCarryingTheExceptionAndTheLoopCarriesOn()
    {
        var clock = new HurriedClock();
        WrittenLines log = new();
        using var supervisor = new DriverConnectionSupervisor(
            new WatchedDriver(),
            new DriverConnectionMonitor(),
            new DriverSignalRelay(NullLogger<DriverSignalRelay>.Instance),
            new RecordingResyncHook(),
            new DriverSupervisionSettings(
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(200),
                ["recording"],
                () => 1.0),
            clock,
            log.For<DriverConnectionSupervisor>());

        await supervisor.StartAsync(CancellationToken.None);
        await Eventually.Happens(() => log.At(LogLevel.Error).Count >= 2, "two rounds that failed");
        await supervisor.StopAsync(CancellationToken.None);

        WrittenLine failed = log.At(LogLevel.Error)[0];

        Assert.Equal("The driver connection loop failed; it will retry.", failed.Text);
        Assert.IsType<NotSupportedException>(failed.Thrown);
    }

    private static double[] MillisecondsOf(IReadOnlyCollection<TimeSpan> waits, int count)
        => [.. waits.Take(count).Select(wait => wait.TotalMilliseconds)];
}

using Carina.Broadcast.Tables;
using Carina.BroadcastTestSupport;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Collection;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

using EventId = Carina.Domain.Programmes.EventId;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Collection;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RideAlongHarvesterTests(RepositoryDatabase database)
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task ARecordingTakesTheGuideAlongWithItWithoutAskingForATuner()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out SessionId recording);

        await using ServiceProvider provider = Provider(driver);
        await RunAsync(provider, async () => await ProgrammeAsync(network) is not null);

        Assert.Empty(driver.Started);
        Assert.Equal([DriverEndpoints.PiggybackSubscriber], driver.RiddenAs);
        Assert.NotEqual(default, recording);
    }

    [Fact]
    public async Task HowManyEventsRidingAlongThrewAwayIsSaidInTheLog()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out _, carried: [0, 1]);
        var log = new HeardLog();

        await using ServiceProvider provider = Provider(driver, log: log);
        await RunAsync(provider, async () => await ProgrammeAsync(network) is not null);

        Assert.Contains(log.Entries, entry =>
            entry.TryGetValue("Discarded", out object? discarded) && discarded is 1
            && entry.TryGetValue("Clamped", out object? clamped) && clamped is 0);
    }

    [Fact(DisplayName = "what riding along with a session cost is said in the log when it writes the guide down")]
    public async Task WhatRidingAlongWithASessionCostIsSaidInTheLog()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out SessionId recording);
        var log = new HeardLog();

        await using ServiceProvider provider = Provider(driver, log: log);
        await RunAsync(provider, async () => await ProgrammeAsync(network) is not null);

        IReadOnlyDictionary<string, object?> cost = log.Entries.Last(entry => entry.ContainsKey("ReadingMilliseconds"));

        Assert.Equal(recording.Value, cost["SessionId"]);
        Assert.True(cost["Bytes"] is long and > 0, $"the ride is said to have read {cost["Bytes"]} byte(s)");
        Assert.True(cost["ReadingMilliseconds"] is double and >= 0);
        Assert.True(cost["WritingMilliseconds"] is double and > 0);
        Assert.True(cost["AllocatedBytes"] is long and >= 0);
        Assert.True(cost["ElapsedSeconds"] is double and > 0);
    }

    [Fact]
    public async Task OurOwnCollectionSessionsAreNotRiddenAlongWith()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out _, SessionPurpose.Survey);

        await using ServiceProvider provider = Provider(driver);
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(300), Cancel);
        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        Assert.Empty(driver.RiddenAs);
    }

    [Fact]
    public async Task RidingAlongCanBeTurnedOff()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out _);

        await using ServiceProvider provider = Provider(driver, new CollectionSettings { RidesAlong = false });
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(300), Cancel);
        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        Assert.Empty(driver.RiddenAs);
    }

    [Fact]
    public async Task OneSessionIsOnlyRiddenOnceHoweverOftenItIsSeen()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out _);

        await using ServiceProvider provider = Provider(
            driver,
            new CollectionSettings { BetweenSessionChecks = TimeSpan.FromMilliseconds(20) });
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(400), Cancel);
        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        Assert.Single(driver.RiddenAs);
    }

    [Fact(DisplayName = "a ride that throws is one error with the exception and the session, and the harvester keeps going")]
    public async Task ARideThatThrowsIsOneErrorWithTheExceptionAndTheSession()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out SessionId recording);
        var lines = new WrittenLines();

        driver.Script(TuningParameters.Terrestrial(22), new ChannelScript
        {
            Paced = () => PacedStream.FallingOverWith(new InvalidDataException("The stream could not be read as one.")),
        });

        await using ServiceProvider provider = Provider(driver, log: lines);
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);

        for (int attempt = 0; attempt < 200 && lines.At(LogLevel.Error).Count == 0; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), Cancel);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancel);
        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        WrittenLine failed = Assert.Single(lines.At(LogLevel.Error));

        Assert.StartsWith("Riding along with", failed.Text, StringComparison.Ordinal);
        Assert.IsType<InvalidDataException>(failed.Thrown);
        Assert.Equal(recording.Value, failed.Value("SessionId"));
        Assert.Single(driver.RiddenAs);
    }

    [Fact(DisplayName = "what a ride cost is said only at Debug, and what it wrote is kept only when it wrote something")]
    public async Task WhatARideCostIsSaidOnlyAtDebugAndWhatItWroteIsKeptOnlyWhenItWroteSomething()
    {
        int network = NextNetwork();
        ScriptedDriverClient driver = Recording(network, out _);
        var lines = new WrittenLines();

        await using ServiceProvider provider = Provider(driver, log: lines);
        await RunAsync(provider, async () => await ProgrammeAsync(network) is not null);

        WrittenLine[] ridden = [.. lines.Starting("Riding along with")];

        Assert.All(
            ridden.Where(line => line.Value("ReadingMilliseconds") is not null),
            line => Assert.Equal(LogLevel.Debug, line.Level));
        Assert.All(
            ridden.Where(line => line.Value("Added") is not null),
            line => Assert.Equal(
                line.Value("Added") is > 0 || line.Value("Updated") is > 0 ? LogLevel.Information : LogLevel.Debug,
                line.Level));
        Assert.Contains(ridden, line => line.Level is LogLevel.Information && line.Value("Added") is 1);
    }

    [Fact(DisplayName = "a session whose stream the driver could not be reached for is a warning with what went wrong")]
    public async Task ASessionWhoseStreamTheDriverCouldNotBeReachedForIsAWarning()
    {
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        SessionId gone = SessionId.Parse("recording-gone");

        driver.Open.Add(new SessionSnapshot(
            gone,
            SessionPurpose.Recording,
            driver.DeviceId,
            SessionState.Active,
            DateTimeOffset.UnixEpoch));

        await using ServiceProvider provider = Provider(driver, log: lines);
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);

        for (int attempt = 0; attempt < 200 && lines.Saying("could not begin").Count == 0; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), Cancel);
        }

        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        WrittenLine refused = Assert.Single(lines.Saying("could not begin"));

        Assert.Equal(LogLevel.Warning, refused.Level);
        Assert.Equal(gone.Value, refused.Value("SessionId"));
        Assert.Equal(DriverCallOutcome.Unreachable, refused.Value("Outcome"));
    }

    [Fact]
    public async Task ADriverThatDoesNotSayWhichSessionsItHoldsIsOneWarningWithWhatWasThrownUntilItAnswersAgain()
    {
        IOException thrown = new("the socket was not there");
        var driver = new ScriptedDriverClient
        {
            ActiveSessionsAnswer = DriverCall<IReadOnlyList<SessionSnapshot>>.Unreachable(
                "the driver did not answer",
                thrown),
        };
        var lines = new WrittenLines();

        await using ServiceProvider provider = Provider(driver, log: lines);
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);
        await HeardAsync(lines, "did not say which sessions it holds");
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancel);

        driver.ActiveSessionsAnswer = null;

        await HeardAsync(lines, "says again which sessions it holds");
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancel);
        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        WrittenLine silent = Assert.Single(lines.Saying("did not say which sessions it holds"));

        Assert.Equal(LogLevel.Warning, silent.Level);
        Assert.Same(thrown, silent.Thrown);
        Assert.Equal(DriverCallOutcome.Unreachable, silent.Value("Outcome"));
        Assert.Equal("the driver did not answer", silent.Only("Reason"));
        Assert.Equal(LogLevel.Information, Assert.Single(lines.Saying("says again which sessions it holds")).Level);
        Assert.Empty(lines.At(LogLevel.Error));
    }

    private static async Task HeardAsync(WrittenLines lines, string saying)
    {
        for (int attempt = 0; attempt < 200 && lines.Saying(saying).Count == 0; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), Cancel);
        }
    }

    private static RideAlongHarvester HarvesterIn(ServiceProvider provider)
        => provider.GetServices<IHostedService>().OfType<RideAlongHarvester>().Single();

    private static async Task RunAsync(ServiceProvider provider, Func<Task<bool>> settled)
    {
        RideAlongHarvester harvester = HarvesterIn(provider);
        using var stopping = new CancellationTokenSource();

        await harvester.StartAsync(stopping.Token);

        for (int attempt = 0; attempt < 200 && !await settled(); attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), Cancel);
        }

        await stopping.CancelAsync();
        await harvester.StopAsync(Cancel);

        Assert.True(await settled(), "riding along never wrote the guide it gathered");
    }

    private static ScriptedDriverClient Recording(
        int network,
        out SessionId sessionId,
        SessionPurpose purpose = SessionPurpose.Recording,
        int[]? carried = null)
    {
        var driver = new ScriptedDriverClient();
        TuningParameters tuning = TuningParameters.Terrestrial(22);

        driver.Script(tuning, new ChannelScript { Bytes = Schedule(network, carried ?? [1]) });
        sessionId = SessionId.Parse("recording-1");
        driver.Hold(sessionId, tuning);
        driver.Open.Add(new SessionSnapshot(
            sessionId,
            purpose,
            driver.DeviceId,
            SessionState.Active,
            DateTimeOffset.UnixEpoch));

        return driver;
    }

    private ServiceProvider Provider(
        ScriptedDriverClient driver,
        CollectionSettings? settings = null,
        ILoggerProvider? log = null)
        => database.Infrastructure(replace =>
        {
            if (log is not null)
            {
                replace.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Debug));
                replace.AddSingleton(log);
            }

            CollectionFixtures.WriterOnAStillClock(replace);
            replace.AddSingleton<IDriverClient>(driver);
            replace.AddSingleton(settings ?? new CollectionSettings
            {
                BetweenSessionChecks = TimeSpan.FromMilliseconds(20),
            });
        });

    private async Task<Programme?> ProgrammeAsync(int network)
    {
        await using ServiceProvider container = database.Infrastructure();
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<IProgrammeRepository>().FindAsync(
            new ProgrammeId(new NetworkId(network), new ServiceId(1049), new EventId(1)),
            Cancel);
    }

    private static byte[] ScheduledEvent(int carried)
        =>
        [
            (byte)(carried >> 8), (byte)(carried & 0xFF),
            0xEF, 0x55, 0x22, 0x57, 0x00,
            0x00, 0x03, 0x00,
            0x00, 0x00,
        ];

    private static int NextNetwork() => BroadcastIds.NextNetwork();

    private static byte[] Schedule(int network, int[] carried)
        => [.. new TransportStreamWriter(EventInformationTable.Pid)
            .Sections(new SectionWriter
            {
                TableId = EventInformationTable.FirstScheduleActualTableId,
                TableIdExtension = 1049,
                LastSectionNumber = 0,
                Body =
                [
                    0x00, 0x01,
                    (byte)(network >> 8), (byte)(network & 0xFF),
                    0x00, EventInformationTable.FirstScheduleActualTableId,
                    .. carried.SelectMany(ScheduledEvent),
                ],
            }.ToBytes())
            .Packets
            .SelectMany(packet => packet.ToArray())];
}

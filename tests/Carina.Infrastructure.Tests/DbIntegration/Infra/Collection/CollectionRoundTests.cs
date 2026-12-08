using Carina.Broadcast.Descriptors;
using Carina.Broadcast.Tables;
using Carina.BroadcastTestSupport;
using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Domain.Events;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Clocks;
using Carina.Infrastructure.Tests.Fixtures.Collection;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

using EventId = Carina.Domain.Programmes.EventId;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Collection;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class CollectionRoundTests(RepositoryDatabase database)
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task EveryStreamIsVisitedAndWhatItGaveIsWrittenDown()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CollectionRound round = Round(scope);

        RoundResult walked = await round.WalkAsync(
            [Stream(network, 1, 22), Stream(network, 2, 24)],
            Cancel, Cancel);

        Assert.Equal(new RoundResult(2, 2, 0), walked);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<StreamVisit> visits = await Visits(reading).ListAsync(Cancel);

        Assert.Equal(2, visits.Count(visit => visit.NetworkId.Value == network));
        Assert.All(
            visits.Where(visit => visit.NetworkId.Value == network),
            visit => Assert.Equal(VisitOutcome.BasicOnly, visit.Outcome));
    }

    [Fact]
    public async Task HowManyEventsAVisitThrewAwayIsSaidInTheLog()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var log = new HeardLog();

        driver.Script(
            TuningParameters.Terrestrial(22),
            new ChannelScript { Bytes = Schedule(network, 1, carried: [0, 1]) });

        await using ServiceProvider container = Container(driver, logger: log.For<CollectionRound>());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope)
            .WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Contains(log.Entries, entry =>
            entry.TryGetValue("Discarded", out object? discarded) && discarded is 1
            && entry.TryGetValue("Clamped", out object? clamped) && clamped is 0);
    }

    [Fact]
    public async Task AStreamThatCameBackShortIsCountedAndItsLedgerSaysSo()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Equal(new RoundResult(1, 0, 1), walked);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit? visit = await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel);

        Assert.Equal(VisitOutcome.NoLock, visit!.Outcome);
        Assert.Equal(1, visit.ConsecutiveIncomplete);
    }

    [Fact]
    public async Task AStreamStillBackingOffIsNotVisitedAgainYet()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CollectionRound round = Round(scope);

        await round.WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Equal(new RoundResult(0, 0, 0), await round.WalkAsync([Stream(network, 1, 22)], Cancel, Cancel));
    }

    [Fact]
    public async Task AHurriedWalkVisitsAStreamThatIsStillBackingOff()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CollectionRound round = Round(scope);

        await round.WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Equal(
            new RoundResult(1, 0, 1),
            await round.WalkAsync([Stream(network, 1, 22)], Cancel, Cancel, hurried: true));
    }

    [Fact]
    public async Task AHurriedWalkAsksTheDriverForTheHurriedPurpose()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel, hurried: true);

        Assert.Equal([SessionPurpose.SurveyNow], driver.Purposes);
    }

    [Fact]
    public async Task ComingBackShortTwiceAddsUpInTheLedger()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await using ServiceProvider container = Container(driver, new CollectionSettings { BeforeRetrying = TimeSpan.Zero });
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CollectionRound round = Round(scope);

        await round.WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);
        await round.WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit? visit = await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel);

        Assert.Equal(2, visit!.ConsecutiveIncomplete);
    }

    [Fact]
    public async Task OneStreamFailingOutrightDoesNotStopTheOnesBehindIt()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { UnreachableFrom = "adapter0" };

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope).WalkAsync(
            [Stream(network, 1, 22), Stream(network, 2, 24)],
            Cancel, Cancel);

        Assert.Equal(2, walked.Visited);
    }

    [Fact(DisplayName = "a visit the driver could not be reached to start stops the walk there with one warning that carries what was thrown, and the streams behind it are not visited")]
    public async Task AVisitTheDriverCouldNotBeReachedToStartStopsTheWalkThere()
    {
        int network = NextNetwork();
        var unreachable = new HttpRequestException("the connection was refused");
        var driver = new ScriptedDriverClient
        {
            UnreachableFrom = "The driver did not answer within 5 seconds.",
            UnreachableCause = unreachable,
        };
        var lines = new WrittenLines();

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));
        driver.Script(TuningParameters.Terrestrial(26), Carrying(network, 3));

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope).WalkAsync(
            [Stream(network, 1, 22), Stream(network, 2, 24), Stream(network, 3, 26)],
            Cancel, Cancel);

        Assert.Equal(new RoundResult(2, 0, 1) { Interrupted = 1 }, walked);
        Assert.Equal([TuningParameters.Terrestrial(22), TuningParameters.Terrestrial(24)], driver.Started);

        WrittenLine visited = Assert.Single(lines.Starting("Visiting "));
        WrittenLine stops = Assert.Single(lines.Starting("The driver could not be reached to start a guide visit"));

        Assert.Equal((LogLevel.Warning, 1), (visited.Level, visited.Value("TransportStreamId")));
        Assert.Equal(LogLevel.Warning, stops.Level);
        Assert.Same(unreachable, stops.Thrown);
        Assert.Equal(network, stops.Value("NetworkId"));
        Assert.Equal(2, stops.Value("TransportStreamId"));
        Assert.Equal("The driver did not answer within 5 seconds", stops.Value("Detail"));
        Assert.DoesNotContain("..", stops.Text, StringComparison.Ordinal);
        Assert.Contains("this walk stops here", stops.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "walks the driver cannot be reached for are one warning and then debug, and the first visit the driver starts again is one line")]
    public async Task WalksTheDriverCannotBeReachedForAreOneWarningAndTheirEndOneLine()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        BroadcastStream[] offered = [Stream(network, 1, 22)];

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());

        await WalkedInAScopeOfItsOwnAsync(container, offered);
        driver.UnreachableFrom = "the driver did not answer";
        await WalkedInAScopeOfItsOwnAsync(container, offered);
        await WalkedInAScopeOfItsOwnAsync(container, offered);
        driver.UnreachableFrom = null;
        await WalkedInAScopeOfItsOwnAsync(container, offered);
        await WalkedInAScopeOfItsOwnAsync(container, offered);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Debug],
            lines.Starting("The driver could not be reached to start a guide visit").Select(line => line.Level));

        WrittenLine back = Assert.Single(lines.Saying(CollectionRound.WalksGoOn));

        Assert.Equal(LogLevel.Information, back.Level);
        Assert.Empty(lines.Starting("Visiting "));
    }

    [Fact(DisplayName = "a stream that keeps coming back the same way is said once, and that it gives a guide again is said only after that")]
    public async Task AStreamThatKeepsComingBackTheSameWayIsSaidOnceAndItsReturnOnlyAfterThat()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        BroadcastStream[] offered = [Stream(network, 1, 22), Stream(network, 2, 24)];

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());

        await WalkedInAScopeOfItsOwnAsync(container, offered);
        await WalkedInAScopeOfItsOwnAsync(container, offered);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Debug],
            lines.Starting("Visiting ").Select(line => line.Level));
        Assert.Empty(lines.Saying("gives a guide again"));

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await WalkedInAScopeOfItsOwnAsync(container, offered);
        await WalkedInAScopeOfItsOwnAsync(container, offered);

        WrittenLine back = Assert.Single(lines.Saying("gives a guide again"));

        Assert.Equal(LogLevel.Information, back.Level);
        Assert.Equal(network, back.Value("NetworkId"));
        Assert.Equal(1, back.Value("TransportStreamId"));
    }

    [Fact(DisplayName = "a stream that is broken off for another reason than before is a warning anew that carries the new reason")]
    public async Task AStreamBrokenOffForAnotherReasonThanBeforeIsAWarningAnew()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        BroadcastStream[] offered = [Stream(network, 1, 22)];

        driver.Script(TuningParameters.Terrestrial(22), new ChannelScript { Paced = () => PacedStream.Torn() });

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());

        await WalkedInAScopeOfItsOwnAsync(container, offered);
        await WalkedInAScopeOfItsOwnAsync(container, offered);

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await WalkedInAScopeOfItsOwnAsync(container, offered);
        await WalkedInAScopeOfItsOwnAsync(container, offered);

        WrittenLine[] said = [.. lines.Starting("Visiting ")];

        Assert.Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Warning, LogLevel.Debug], said.Select(line => line.Level));
        Assert.Equal(
            [VisitOutcome.Interrupted, VisitOutcome.Interrupted, VisitOutcome.NoLock, VisitOutcome.NoLock],
            said.Select(line => line.Value("Outcome")));
        Assert.IsType<IOException>(said[0].Thrown);
        Assert.Null(said[2].Thrown);
    }

    [Fact(DisplayName = "a visit that came back short is still said, with its stream and why, when writing it down throws")]
    public async Task AVisitThatCameBackShortIsStillSaidWhenWritingItDownThrows()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        var unwritten = new InvalidOperationException("the ledger fell over");

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await using ServiceProvider container = Container(
            driver,
            logger: lines.For<CollectionRound>(),
            also: replace => replace.AddSingleton<IAppEventPublisher>(new EventsThatCannotBeSignalled(unwritten)));
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        InvalidOperationException surfaced = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel));

        Assert.Same(unwritten, surfaced);

        WrittenLine said = Assert.Single(lines.Starting("Visiting "));

        Assert.Equal(LogLevel.Warning, said.Level);
        Assert.Equal((network, 1, VisitOutcome.NoLock), (said.Value("NetworkId"), said.Value("TransportStreamId"), said.Value("Outcome")));
    }

    [Fact(DisplayName = "writing the guide down past the longest visit is written down and said as a warning every time, and ends the walk there without the streams behind it")]
    public async Task WritingTheGuideDownPastTheLongestVisitEndsTheWalkThere()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        BroadcastStream[] offered = [Stream(network, 1, 22), Stream(network, 2, 24)];

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(
            driver,
            new CollectionSettings { LongestVisit = TimeSpan.FromMilliseconds(300) },
            logger: lines.For<CollectionRound>(),
            also: CollectionFixtures.WriterThatNeverEnds);

        RoundResult first = await WalkedInAScopeOfItsOwnAsync(container, offered);
        RoundResult second = await WalkedInAScopeOfItsOwnAsync(container, offered);

        Assert.Equal(new RoundResult(1, 0, 0) { Interrupted = 1 }, first);
        Assert.Equal(first, second);
        Assert.Equal([TuningParameters.Terrestrial(22), TuningParameters.Terrestrial(22)], driver.Started);

        WrittenLine[] said = [.. lines.Starting("Visiting ")];

        Assert.Equal([LogLevel.Warning, LogLevel.Warning], said.Select(line => line.Level));
        Assert.All(said, line => Assert.IsAssignableFrom<OperationCanceledException>(line.Thrown));
        Assert.All(said, line => Assert.Equal((network, 1), (line.Value("NetworkId"), line.Value("TransportStreamId"))));
        Assert.All(
            said,
            line => Assert.Contains("the rest of this walk is given up and the next sweep starts over", line.Text, StringComparison.Ordinal));
        Assert.Empty(lines.Saying("The driver went away"));

        await using AsyncServiceScope reading = container.CreateAsyncScope();

        Assert.Equal(
            VisitOutcome.Interrupted,
            (await Visits(reading).FindAsync(new NetworkId(network), new TransportStreamId(1), Cancel))!.Outcome);
        Assert.Null(await Visits(reading).FindAsync(new NetworkId(network), new TransportStreamId(2), Cancel));
    }

    [Fact(DisplayName = "a visit that throws is one error with the exception, is counted as broken off and does not stop the stream behind it")]
    public async Task AVisitThatThrowsIsOneErrorWithTheExceptionAndTheWalkCarriesOn()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        var thrown = new InvalidOperationException("the visit fell over");
        BroadcastStream[] offered = [Stream(network, 1, 22), Stream(network, 2, 24)];

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));
        driver.Starting = tuning =>
        {
            if (tuning.Equals(TuningParameters.Terrestrial(22)))
            {
                throw thrown;
            }
        };

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());

        RoundResult walked = await WalkedInAScopeOfItsOwnAsync(container, offered);

        Assert.Equal(new RoundResult(2, 1, 0) { Interrupted = 1 }, walked);

        WrittenLine failed = Assert.Single(lines.Starting("Visiting "));

        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Same(thrown, failed.Thrown);
        Assert.Equal(network, failed.Value("NetworkId"));
        Assert.Equal(1, failed.Value("TransportStreamId"));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit? recorded = await Visits(reading).FindAsync(new NetworkId(network), new TransportStreamId(1), Cancel);

        Assert.Equal(VisitOutcome.Interrupted, recorded!.Outcome);

        await WalkedInAScopeOfItsOwnAsync(container, offered);

        Assert.Equal(
            [LogLevel.Error, LogLevel.Debug],
            lines.Starting("Visiting ").Select(line => line.Level));
    }

    [Fact(DisplayName = "a cancellation that is neither the driver going away nor the walk being called off is a failed visit, not the end of the walk")]
    public async Task ACancellationThatIsNobodysSignalIsAFailedVisitAndNotTheEndOfTheWalk()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        using var interruption = new CancellationTokenSource();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));
        driver.Starting = tuning =>
        {
            if (tuning.Equals(TuningParameters.Terrestrial(22)))
            {
                throw new TaskCanceledException("a call of its own ran out of time");
            }
        };

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope).WalkAsync(
            [Stream(network, 1, 22), Stream(network, 2, 24)],
            interruption.Token,
            Cancel);

        Assert.Equal(new RoundResult(2, 1, 0) { Interrupted = 1 }, walked);
        Assert.Empty(lines.Saying("The driver went away"));
        Assert.IsType<TaskCanceledException>(Assert.Single(lines.At(LogLevel.Error)).Thrown);
    }

    [Fact(DisplayName = "the driver going away mid-walk is a warning that names the stream, after the stream is written down")]
    public async Task TheDriverGoingAwayMidWalkIsAWarningThatNamesTheStream()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var lines = new WrittenLines();
        using var interruption = new CancellationTokenSource();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Starting = _ =>
        {
            interruption.Cancel();

            throw new OperationCanceledException(interruption.Token);
        };

        await using ServiceProvider container = Container(driver, logger: lines.For<CollectionRound>());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], interruption.Token, Cancel);

        WrittenLine away = Assert.Single(lines.Kept);

        Assert.Equal(LogLevel.Warning, away.Level);
        Assert.StartsWith("The driver went away mid-walk", away.Text, StringComparison.Ordinal);
        Assert.Equal(network, away.Value("NetworkId"));
        Assert.Equal(1, away.Value("TransportStreamId"));
    }

    private static async Task<RoundResult> WalkedInAScopeOfItsOwnAsync(
        ServiceProvider container,
        IReadOnlyList<BroadcastStream> offered)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Round(scope).WalkAsync(offered, Cancel, Cancel, hurried: true);
    }

    [Fact]
    public async Task NothingToVisitWalksNowhere()
    {
        await using ServiceProvider container = Container(new ScriptedDriverClient());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Equal(
            new RoundResult(0, 0, 0),
            await Round(scope).WalkAsync([], Cancel, Cancel));
    }

    [Fact]
    public async Task ABusyTunerIsWaitedOutRatherThanCountedAgainstTheStream()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { BusyRefusalsRemaining = 2 };
        var clock = new HurriedClock();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver, clock: clock);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope)
            .WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Equal(new RoundResult(1, 1, 0), walked);
        Assert.Equal(2, clock.Waits.Count);
    }

    [Fact]
    public async Task TheWaitsOnFullTunersAreSpentOnceAWalkHoweverManyStreamsAreTurnedAway()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { BusyRefusalsRemaining = 100 };
        var clock = new HurriedClock();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver, clock: clock);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope)
            .WalkAsync([Stream(network, 1, 22), Stream(network, 2, 24)], Cancel, Cancel);

        Assert.Equal(new RoundResult(0, 0, 0, TurnedAway: 2), walked);
        Assert.Equal(new CollectionSettings().WhenTunersAreFull.FailureCeiling - 1, clock.Waits.Count);
        Assert.Equal(new CollectionSettings().WhenTunersAreFull.WaitBeforeTheCeiling(), Sum(clock.Waits));
        Assert.Equal(100 - (2 * new CollectionSettings().WhenTunersAreFull.FailureCeiling), driver.BusyRefusalsRemaining);
    }

    [Fact]
    public async Task EveryStreamTurnedAwayIsWrittenDownAsInterruptedAndCountedAgainstNone()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { BusyRefusalsRemaining = 100 };

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver, clock: new HurriedClock());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope)
            .WalkAsync([Stream(network, 1, 22), Stream(network, 2, 24)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit[] recorded =
        [
            .. (await Visits(reading).ListAsync(Cancel))
                .Where(visit => visit.NetworkId.Value == network),
        ];

        Assert.Equal(2, recorded.Length);
        Assert.All(recorded, visit => Assert.Equal(VisitOutcome.Interrupted, visit.Outcome));
        Assert.All(recorded, visit => Assert.Equal(0, visit.ConsecutiveIncomplete));
    }

    [Fact]
    public async Task AStreamTurnedAwayDoesNotKeepTheWalkFromTheOnesBehindIt()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var clock = new HurriedClock();

        driver.Script(TuningParameters.Terrestrial(22), EveryTunerBusy());
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver, clock: clock);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope)
            .WalkAsync([Stream(network, 1, 22), Stream(network, 2, 24)], Cancel, Cancel);

        Assert.Equal(new RoundResult(1, 1, 0, TurnedAway: 1), walked);
        Assert.Single(driver.Started, TuningParameters.Terrestrial(24));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IStreamVisitRepository visits = Visits(reading);

        Assert.Equal(
            VisitOutcome.Interrupted,
            (await visits.FindAsync(new NetworkId(network), new TransportStreamId(1), Cancel))!.Outcome);
        Assert.Equal(
            VisitOutcome.BasicOnly,
            (await visits.FindAsync(new NetworkId(network), new TransportStreamId(2), Cancel))!.Outcome);
    }

    [Fact]
    public async Task OnlyTheStreamsTurnedAwayAreTriedAgainAfterTheWait()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { BusyRefusalsRemaining = 1 };
        var clock = new HurriedClock();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver, clock: clock);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope)
            .WalkAsync([Stream(network, 1, 22), Stream(network, 2, 24)], Cancel, Cancel);

        Assert.Equal(new RoundResult(2, 2, 0), walked);
        Assert.Equal([TuningParameters.Terrestrial(24), TuningParameters.Terrestrial(22)], driver.Started);
        Assert.Single(clock.Waits);
    }

    [Fact]
    public async Task AStreamTurnedAwayKeepsWhatItsLastVisitCounted()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        CollectionSettings dueAtOnce = new() { BetweenVisits = TimeSpan.Zero };

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver, dueAtOnce);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        driver.BusyRefusalsRemaining = 100;

        await using ServiceProvider later = Container(driver, dueAtOnce, new HurriedClock());
        await using AsyncServiceScope again = later.CreateAsyncScope();

        await Round(again).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;

        Assert.Equal(VisitOutcome.Interrupted, visit.Outcome);
        Assert.Single(visit.Tally);
    }

    [Fact]
    public async Task AStreamTheDriverLeftWhileItWasTriedAgainIsWrittenDownOnceAndNotCountedAsTurnedAway()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { BusyRefusalsRemaining = 2 };
        using var interruption = new CancellationTokenSource();
        int asked = 0;

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));
        driver.Starting = _ =>
        {
            asked++;

            if (asked == 3)
            {
                interruption.Cancel();

                throw new OperationCanceledException(interruption.Token);
            }
        };

        await using ServiceProvider container = Container(driver, clock: new HurriedClock());
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult walked = await Round(scope)
            .WalkAsync([Stream(network, 1, 22), Stream(network, 2, 24)], interruption.Token, Cancel);

        Assert.Equal(new RoundResult(0, 0, 0, TurnedAway: 1), walked);
        Assert.Equal(3, asked);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit[] recorded =
        [
            .. (await Visits(reading).ListAsync(Cancel))
                .Where(visit => visit.NetworkId.Value == network),
        ];

        Assert.Equal(2, recorded.Length);
        Assert.All(recorded, visit => Assert.Equal(VisitOutcome.Interrupted, visit.Outcome));
    }

    private static TimeSpan Sum(IEnumerable<TimeSpan> waits)
        => waits.Aggregate(TimeSpan.Zero, (total, wait) => total + wait);

    private static ChannelScript EveryTunerBusy()
        => new() { Refusal = new DriverProblem(SessionRefusalTitles.NoDeviceFree, ["Every usable tuner is busy."]) };

    [Fact]
    public async Task AStreamDeclaringAServiceTheCatalogueDoesNotHoldSuggestsARescan()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var events = new SilentEvents();
        var board = new RescanNoticeBoard(events, TimeProvider.System);

        driver.Script(
            TuningParameters.Terrestrial(22),
            new ChannelScript { Bytes = [.. Schedule(network, 1), .. Described(network, 1, [1049, 1050])] });

        await using ServiceProvider container = Container(driver, board: board);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        RescanNotice only = Assert.Single(board.Standing);

        Assert.Equal(RescanReason.ServicesAppeared, only.Hint.Reason);
        Assert.Equal([1050], only.Hint.Services.Select(service => service.Value));
        Assert.Equal([AppEventName.Tuners], events.Signalled);
    }

    [Fact]
    public async Task AStreamDeclaringExactlyWhatWeHoldSuggestsNothing()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var events = new SilentEvents();
        var board = new RescanNoticeBoard(events, TimeProvider.System);

        driver.Script(
            TuningParameters.Terrestrial(22),
            new ChannelScript { Bytes = [.. Schedule(network, 1), .. Described(network, 1, [1049])] });

        await using ServiceProvider container = Container(driver, board: board);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Empty(board.Standing);
        Assert.Empty(events.Signalled);
    }

    [Fact]
    public async Task AChannelThatWouldNotLockIsReportedToTheTuner()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var reports = new RememberedTuneReports();
        var candidateChannelId = CandidateChannelId.New();

        driver.Script(TuningParameters.Terrestrial(22), ChannelScript.NoLock());

        await using ServiceProvider container = Container(driver, reports: reports);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope)
            .WalkAsync([TunedWith(Stream(network, 1, 22), candidateChannelId)], Cancel, Cancel);

        Assert.Equal([candidateChannelId], reports.Failures);
        Assert.Empty(reports.Reached);
    }

    [Fact]
    public async Task AStreamThatLockedButNeverFinishedItsGuideIsNotReportedAsAFailure()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();
        var reports = new RememberedTuneReports();
        var candidateChannelId = CandidateChannelId.New();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver, reports: reports);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope)
            .WalkAsync([TunedWith(Stream(network, 1, 22), candidateChannelId)], Cancel, Cancel);

        Assert.Empty(reports.Failures);
        Assert.Equal([candidateChannelId], reports.Reached);
    }

    [Fact]
    public async Task AVisitTheDriverCutShortSaysNothingAboutTheChannelEitherWay()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient { BusyRefusalsRemaining = 100 };
        var reports = new RememberedTuneReports();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver, clock: new HurriedClock(), reports: reports);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope)
            .WalkAsync([TunedWith(Stream(network, 1, 22), CandidateChannelId.New())], Cancel, Cancel);

        Assert.Empty(reports.Failures);
        Assert.Empty(reports.Reached);
    }

    private static BroadcastStream TunedWith(BroadcastStream stream, CandidateChannelId candidateChannelId)
        => stream with { TunedWith = candidateChannelId };

    private static byte[] Described(int network, int stream, IReadOnlyList<int> services)
        => [.. new TransportStreamWriter(ServiceDescriptionTable.Pid)
            .Sections(new SectionWriter
            {
                TableId = ServiceDescriptionTable.ActualStreamTableId,
                TableIdExtension = stream,
                LastSectionNumber = 0,
                Body = new SdtWriter
                {
                    OriginalNetworkId = network,
                    Services = [.. services.Select(service => SdtWriter.Service(
                        service,
                        SiDescriptorWriter.Service(
                            (int)ServiceKind.Television,
                            [],
                            new AribTextWriter().Kanji("試験").ToArray())))],
                }.ToBody(),
            }.ToBytes())
            .Packets
            .SelectMany(packet => packet.ToArray())];

    private ServiceProvider Container(
        ScriptedDriverClient driver,
        CollectionSettings? settings = null,
        TimeProvider? clock = null,
        RescanNoticeBoard? board = null,
        RememberedTuneReports? reports = null,
        ILogger<CollectionRound>? logger = null,
        Action<IServiceCollection>? also = null)
        => database.Infrastructure(replace =>
        {
            replace.AddSingleton<IDriverClient>(driver);
            replace.AddSingleton(settings ?? new CollectionSettings());
            replace.AddSingleton(clock ?? TimeProvider.System);
            replace.AddSingleton(board ?? new RescanNoticeBoard(new SilentEvents(), TimeProvider.System));
            replace.AddSingleton<ITuneFailureReporter>(reports ?? new RememberedTuneReports());
            replace.AddSingleton<IAppEventPublisher>(new SilentEvents());
            replace.AddSingleton(logger ?? NullLogger<CollectionRound>.Instance);
            CollectionFixtures.WriterOnAStillClock(replace);
            also?.Invoke(replace);
        });

    private sealed class EventsThatCannotBeSignalled(Exception thrown) : IAppEventPublisher
    {
        public void Signal(AppEventName name) => throw thrown;
    }

    private static CollectionRound Round(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CollectionRound>();

    private static IProgrammeRepository Programmes(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IProgrammeRepository>();

    private static IStreamVisitRepository Visits(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IStreamVisitRepository>();

    [Fact]
    public async Task WhatEachTableDeclaredAgainstWhatArrivedIsKeptWithTheVisit()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;
        VisitTally counted = Assert.Single(visit.Tally);

        Assert.Equal(1049, counted.ServiceId.Value);
        Assert.Equal(EventInformationTable.FirstScheduleActualTableId, counted.TableId);
        Assert.Equal(EventInformationTable.FirstScheduleActualTableId, counted.LastTableId);
        Assert.Equal(1, counted.SegmentsDeclared);
        Assert.Equal(1, counted.SegmentsHeard);
        Assert.Equal(1, counted.SectionsDeclared);
        Assert.Equal(1, counted.SectionsHeard);
        Assert.Equal(0, counted.VersionChanges);
    }

    [Fact]
    public async Task TheTallyOfASecondVisitReplacesTheFirstWithoutLosingTheLedgerRow()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));

        await using ServiceProvider container = Container(driver);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using ServiceProvider later = Container(driver);
        await using AsyncServiceScope again = later.CreateAsyncScope();

        await Round(again).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;

        Assert.Single(visit.Tally);
    }

    [Fact]
    public async Task HowFarAheadWeWantToSeeIsNotWhatMakesAStreamWorthGoingBackTo()
    {
        int network = NextNetwork();
        DateTime now = DateTime.UtcNow;
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), Carrying(network, 1));
        driver.Script(TuningParameters.Terrestrial(24), Carrying(network, 2));

        await using ServiceProvider container = Container(driver, Aiming(TimeSpan.FromDays(8), TimeSpan.FromDays(3)));
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        IProgrammeRepository programmes = Programmes(scope);
        IStreamVisitRepository visits = Visits(scope);

        await programmes.AddAsync(Reaching(network, 1049, now.AddDays(4)), Cancel);
        await programmes.AddAsync(Reaching(network, 1050, now.AddDays(6)), Cancel);
        await visits.SaveAsync(Settled(network, 1, now.AddHours(-1)), Cancel);
        await visits.SaveAsync(Settled(network, 2, now.AddHours(-48)), Cancel);

        await Round(scope).WalkAsync(
            [Serving(network, 1, 22, 1049), Serving(network, 2, 24, 1050)],
            Cancel, Cancel);

        Assert.Equal(
            [TuningParameters.Terrestrial(24), TuningParameters.Terrestrial(22)],
            driver.Started);
    }

    [Fact]
    public async Task AStreamHeardOnlyInPartKeepsWhatEachVisitHeardAndIsRetriedWithoutStretchingTheWait()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), StayingOpenAfter(LastSegmentOnly(network, 1, carried: 1)));

        await using ServiceProvider container = Container(driver, Lossy);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        RoundResult first = await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        driver.Script(TuningParameters.Terrestrial(22), StayingOpenAfter(LastSegmentOnly(network, 1, carried: 2)));

        await using ServiceProvider later = Container(driver, Lossy);
        await using AsyncServiceScope again = later.CreateAsyncScope();

        RoundResult second = await Round(again).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        Assert.Equal(new RoundResult(1, 0, 1), first);
        Assert.Equal(new RoundResult(1, 0, 1), second);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;
        IProgrammeRepository programmes = Programmes(reading);

        Assert.Equal(VisitOutcome.Incomplete, visit.Outcome);
        Assert.Equal(2, visit.ConsecutiveIncomplete);
        Assert.Equal(0, visit.ConsecutiveUnheard);
        Assert.False(visit.ReachedTheGoal);
        Assert.Equal(
            visit.LastAttemptedAt + new CollectionSettings().BeforeRetrying,
            CollectionBackOff.NotBefore(visit, new CollectionSettings()));
        Assert.NotNull(await programmes.FindAsync(Carried(network, 1), Cancel));
        Assert.NotNull(await programmes.FindAsync(Carried(network, 2), Cancel));
    }

    [Fact]
    public async Task AStreamHeardOnlyInPartWhoseGuideAlreadyReachesTheGoalIsLeftForTheOrdinaryWait()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), StayingOpenAfter(LastSegmentOnly(network, 1, carried: 2)));

        await using ServiceProvider container = Container(driver, Lossy);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Programmes(scope).AddAsync(Reaching(network, 1049, DateTime.UtcNow.AddDays(9)), Cancel);
        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;

        Assert.Equal(VisitOutcome.Incomplete, visit.Outcome);
        Assert.Equal(0, visit.ConsecutiveUnheard);
        Assert.True(visit.ReachedTheGoal);
        Assert.Equal(
            visit.LastAttemptedAt + new CollectionSettings().BetweenVisits,
            CollectionBackOff.NotBefore(visit, new CollectionSettings()));
    }

    [Fact]
    public async Task AServiceThatHoldsNoGuideDoesNotKeepItsStreamFromTheGoal()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), StayingOpenAfter(LastSegmentOnly(network, 1, carried: 2)));

        await using ServiceProvider container = Container(driver, Lossy);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Programmes(scope).AddAsync(Reaching(network, 1049, DateTime.UtcNow.AddDays(9)), Cancel);
        await Round(scope).WalkAsync(
            [Stream(network, 1, 22) with { Services = [new ServiceId(1049), new ServiceId(1433)] }],
            Cancel,
            Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;

        Assert.Equal(VisitOutcome.Incomplete, visit.Outcome);
        Assert.True(visit.ReachedTheGoal);
        Assert.Equal(
            visit.LastAttemptedAt + new CollectionSettings().BetweenVisits,
            CollectionBackOff.NotBefore(visit, new CollectionSettings()));
    }

    [Fact]
    public async Task AStreamThatLocksButCarriesNoneOfItsScheduleStretchesTheWait()
    {
        int network = NextNetwork();
        var driver = new ScriptedDriverClient();

        driver.Script(TuningParameters.Terrestrial(22), StayingOpenAfter(Described(network, 1, [1049])));

        await using ServiceProvider container = Container(driver, Lossy);
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        await Round(scope).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using ServiceProvider later = Container(driver, Lossy);
        await using AsyncServiceScope again = later.CreateAsyncScope();

        await Round(again).WalkAsync([Stream(network, 1, 22)], Cancel, Cancel);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        StreamVisit visit = (await Visits(reading).FindAsync(
            new NetworkId(network),
            new TransportStreamId(1),
            Cancel))!;

        Assert.Equal(VisitOutcome.Incomplete, visit.Outcome);
        Assert.Equal(2, visit.ConsecutiveUnheard);
        Assert.Equal(
            visit.LastAttemptedAt + (new CollectionSettings().BeforeRetrying * 2),
            CollectionBackOff.NotBefore(visit, new CollectionSettings()));
    }

    private static ProgrammeId Carried(int network, int carried)
        => new(new NetworkId(network), new ServiceId(1049), new EventId(carried));

    private static readonly CollectionSettings Lossy = new()
    {
        LongestVisit = TimeSpan.FromSeconds(2),
        BeforeRetrying = TimeSpan.Zero,
    };

    private static ChannelScript StayingOpenAfter(byte[] bytes)
        => new()
        {
            Paced = () =>
            {
                PacedStream stream = PacedStream.InChunksOf(bytes, bytes.Length);

                stream.Allow(1);

                return stream;
            },
        };

    private static byte[] LastSegmentOnly(int network, int stream, int carried)
        => [.. new TransportStreamWriter(EventInformationTable.Pid)
            .Sections(new SectionWriter
            {
                TableId = EventInformationTable.FirstScheduleActualTableId,
                TableIdExtension = 1049,
                SectionNumber = 248,
                LastSectionNumber = 248,
                Body =
                [
                    (byte)(stream >> 8), (byte)(stream & 0xFF),
                    (byte)(network >> 8), (byte)(network & 0xFF),
                    248, EventInformationTable.FirstScheduleActualTableId,
                    .. ScheduledEvent(carried),
                ],
            }.ToBytes())
            .Packets
            .SelectMany(packet => packet.ToArray())];

    private static CollectionSettings Aiming(TimeSpan wanted, TimeSpan revisitsBelow)
        => new()
        {
            WantedCoverage = wanted,
            RevisitsBelow = revisitsBelow,
            BetweenVisits = TimeSpan.Zero,
        };

    private static Programme Reaching(int network, int service, DateTime until)
        => Programme.Discover(
            new ProgrammeBroadcast(
                new ProgrammeId(new NetworkId(network), new ServiceId(service), new EventId(1)),
                new TransportStreamId(1),
                until.AddMinutes(-30),
                until,
                "報道",
                string.Empty,
                false),
            until.AddMinutes(-30));

    private static StreamVisit Settled(int network, int stream, DateTime at)
        => StreamVisit.Record(
            new NetworkId(network),
            new TransportStreamId(stream),
            VisitOutcome.BasicOnly,
            at,
            TimeSpan.FromSeconds(1));

    private static BroadcastStream Serving(int network, int stream, int channel, int service)
        => new(
            new NetworkId(network),
            new TransportStreamId(stream),
            TuningParameters.Terrestrial(channel),
            [new ServiceId(service)]);

    private static BroadcastStream Stream(int network, int stream, int channel)
        => new(
            new NetworkId(network),
            new TransportStreamId(stream),
            TuningParameters.Terrestrial(channel),
            [new ServiceId(1049)]);

    private static ChannelScript Carrying(int network, int stream)
        => new() { Bytes = Schedule(network, stream) };

    private static byte[] Schedule(int network, int stream, int[]? carried = null)
        => [.. new TransportStreamWriter(EventInformationTable.Pid)
            .Sections(new SectionWriter
            {
                TableId = EventInformationTable.FirstScheduleActualTableId,
                TableIdExtension = 1049,
                LastSectionNumber = 0,
                Body =
                [
                    (byte)(stream >> 8), (byte)(stream & 0xFF),
                    (byte)(network >> 8), (byte)(network & 0xFF),
                    0x00, EventInformationTable.FirstScheduleActualTableId,
                    .. (carried ?? [1]).SelectMany(ScheduledEvent),
                ],
            }.ToBytes())
            .Packets
            .SelectMany(packet => packet.ToArray())];

    private static byte[] ScheduledEvent(int carried)
        =>
        [
            (byte)(carried >> 8), (byte)(carried & 0xFF),
            0xEF, 0x55, 0x22, 0x57, 0x00,
            0x00, 0x03, 0x00,
            0x00, 0x00,
        ];

    private static int NextNetwork() => BroadcastIds.NextNetwork();
}

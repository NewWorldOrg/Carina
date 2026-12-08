using Carina.Domain.Streaming;
using Carina.Infrastructure.Streaming;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Streaming;

[Trait("Category", "Unit")]
public sealed class LiveStraySweepTests
{
    private const string Device = "adapter3.frontend0";

    private readonly LiveDriverStandIn driver = new();

    private readonly LiveLeases leases = new();

    private readonly WrittenLines written = new();

    [Fact]
    public async Task BrPs001ALiveSessionTheDriverHoldsThatNoViewerHereIsBehindIsLetGo()
    {
        SessionId left = Held("live-left-behind");

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Equal([(left, LiveStraySweep.LetGoBecause)], driver.Stopped);
    }

    [Fact]
    public async Task BrPs001ALiveSessionThisAppHoldsALeaseOnIsLeftWhereItIs()
    {
        SessionId ours = Held("live-being-watched");
        leases.Take(ours);

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Empty(driver.Stopped);
    }

    [Fact]
    public async Task BrPs001ARecordingIsNeverLetGoHoweverLittleThisAppKnowsOfIt()
    {
        Held("rec-in-progress", SessionPurpose.Recording);
        Held("epg-survey", SessionPurpose.Survey);

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Empty(driver.Stopped);
    }

    [Fact]
    public async Task BrPs001ASessionTheDriverHasAlreadyConcludedIsNotStoppedASecondTime()
    {
        Held("live-already-over", concluded: true);

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Empty(driver.Stopped);
    }

    [Fact]
    public async Task BrPs001ADriverThatCannotBeReachedHasNothingLetGoOfRatherThanEverythingGuessedAt()
    {
        Held("live-left-behind");
        driver.Unreachable = true;

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Empty(driver.Stopped);
    }

    [Fact]
    public async Task BrPs001OnlyTheStraysAreLetGoWhenSomeOfWhatTheDriverHoldsIsOurs()
    {
        SessionId ours = Held("live-ours");
        SessionId theirs = Held("live-theirs");
        Held("rec-running", SessionPurpose.Recording);
        leases.Take(ours);

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Equal([(theirs, LiveStraySweep.LetGoBecause)], driver.Stopped);
    }

    [Fact]
    public async Task BrPs001ASweepThatFoundTheDriverGoneIsFollowedByTheNextOneRatherThanBeingTheLast()
    {
        SessionId left = Held("live-left-behind");
        driver.Unreachable = true;

        var clock = new HandTurnedClock();
        LiveStraySweep sweeping = Sweep(clock);

        await sweeping.StartAsync(CancellationToken.None);
        await Eventually.Happens(() => clock.Pending > 0, "the sweep waits for its first pass");

        clock.Turn(new LiveStraySettings().BeforeFirstSweep);
        await Eventually.Happens(() => driver.ActiveAsked > 0, "the first pass asks the driver");
        Assert.Empty(driver.Stopped);

        driver.Unreachable = false;
        await Eventually.Happens(() => clock.Pending > 0, "the sweep waits for its second pass");
        clock.Turn(new LiveStraySettings().BetweenSweeps);

        await Eventually.Happens(() => driver.Stopped.Count is 1, "the second pass lets the stray go");
        await sweeping.StopAsync(CancellationToken.None);

        Assert.Equal([(left, LiveStraySweep.LetGoBecause)], driver.Stopped);
    }

    [Fact]
    public async Task ADriverThatDoesNotSayWhatItHoldsIsWrittenOnceUntilItAnswersAgain()
    {
        IOException cause = new("the socket was not there.");
        LiveStraySweep sweep = Sweep();

        driver.Unreachable = true;
        driver.UnreachableBecause = cause;

        await sweep.SweepAsync(CancellationToken.None);
        await sweep.SweepAsync(CancellationToken.None);

        WrittenLine told = Assert.Single(written.At(LogLevel.Warning));

        Assert.StartsWith("The driver did not say which sessions it holds", told.Text, StringComparison.Ordinal);
        Assert.Same(cause, told.Thrown);

        driver.Unreachable = false;

        await sweep.SweepAsync(CancellationToken.None);
        await sweep.SweepAsync(CancellationToken.None);

        Assert.Equal(
            LogLevel.Information,
            Assert.Single(written.Starting("The driver says again which sessions it holds")).Level);
    }

    [Fact]
    public async Task AStrayTheDriverCouldNotBeAskedToStopLeavesAWarningSayingTheNextSweepTriesAgain()
    {
        IOException cause = new("the socket was not there.");
        SessionId stray = Held("live-left-behind");

        driver.RefusingEveryStop = true;
        driver.UnreachableBecause = cause;

        await Sweep().SweepAsync(CancellationToken.None);

        WrittenLine told = Assert.Single(written.Saying("could not be stopped"));

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(stray.Value, told.Value("SessionId"));
        Assert.Same(cause, told.Thrown);
    }

    [Fact(DisplayName = "a stray the driver keeps holding is two warnings on the sweep that first finds it and debug on the sweeps after, and is warned of anew once it is gone and back")]
    public async Task AStrayTheDriverKeepsHoldingIsWarnedOfOnTheFirstSweepOnly()
    {
        IOException cause = new("the socket was not there.");
        SessionId stray = Held("live-left-behind");
        LiveStraySweep sweep = Sweep();

        driver.RefusingEveryStop = true;
        driver.UnreachableBecause = cause;

        await sweep.SweepAsync(CancellationToken.None);
        await sweep.SweepAsync(CancellationToken.None);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Warning, LogLevel.Debug, LogLevel.Debug],
            written.At(LogLevel.Debug, LogLevel.Warning).Select(line => line.Level));
        Assert.All(written.At(LogLevel.Debug, LogLevel.Warning), line => Assert.Equal(stray.Value, line.Value("SessionId")));

        SessionSnapshot held = Assert.Single(driver.Active);

        driver.Active.Clear();
        await sweep.SweepAsync(CancellationToken.None);
        driver.Active.Add(held);
        await sweep.SweepAsync(CancellationToken.None);

        Assert.Equal(4, written.At(LogLevel.Warning).Count);
    }

    [Fact]
    public async Task AStrayTheDriverStoppedLeavesNoLineSayingItCouldNotBe()
    {
        Held("live-left-behind");

        await Sweep().SweepAsync(CancellationToken.None);

        Assert.Empty(written.Saying("could not be stopped"));
    }

    private SessionId Held(string id, SessionPurpose purpose = SessionPurpose.Live, bool concluded = false)
    {
        SessionId session = SessionId.Parse(id);

        driver.Active.Add(new SessionSnapshot(
            session,
            purpose,
            Device,
            concluded ? SessionState.Stopped : SessionState.Active,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddHours(4))
        {
            Concluded = concluded,
        });

        return session;
    }

    private LiveStraySweep Sweep(TimeProvider? clock = null)
        => new(
            driver,
            leases,
            new LiveStraySettings(),
            clock ?? TimeProvider.System,
            written.For<LiveStraySweep>());
}

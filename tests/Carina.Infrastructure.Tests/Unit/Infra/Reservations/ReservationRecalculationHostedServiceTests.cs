using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Events;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Reservations;
using Carina.Infrastructure.Rules;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Collection;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.Infrastructure.Tests.Fixtures.Rules;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

using EventId = Carina.Domain.Programmes.EventId;

namespace Carina.Infrastructure.Tests.Unit.Infra.Reservations;

[Trait("Category", "Unit")]
public sealed class ReservationRecalculationHostedServiceTests
{
    private static readonly DateTime Now = new(2026, 8, 28, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private const int Network = 4;

    private const int Carried = 32_736;

    private const int Listed = 1049;

    [Fact]
    public async Task TheFirstPassAfterTheAppStartsReadsEveryRuleAgainstTheWholeGuide()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"));

        await world.Starting();

        await Eventually.Happens(
            () => world.Reservations.Held.Count is 1,
            "the sweep the app asks for on start made the reservation the rule takes");

        await world.Stopping();
    }

    [Fact(DisplayName = "a pass that read the rules says in the log how far it reached, how many rules and programmes it read and how long that took")]
    public async Task APassThatReadTheRulesSaysInTheLogHowManyItReadAndHowLongThatTook()
    {
        HeardLog log = new();
        using World world = World.Of(log: log);
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"), Broadcast(2, "river fishing"));

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        IReadOnlyDictionary<string, object?> said = Assert.Single(
            log.Entries,
            entry => entry.ContainsKey("Milliseconds") && entry.ContainsKey("Rules"));

        Assert.Equal(RecalculationReach.Everything, pass.Reach);
        Assert.Equal(RecalculationReach.Everything, said["Reach"]);
        Assert.Equal(1, said["Rules"]);
        Assert.Equal(2, said["Programmes"]);
        Assert.Equal(pass.Applied!.Took.TotalMilliseconds, said["Milliseconds"]);
    }

    [Fact(DisplayName = "a pass that did not read the rules says nothing of how long reading them took")]
    public async Task APassThatDidNotReadTheRulesSaysNothingOfHowLongReadingThemTook()
    {
        HeardLog log = new();
        using World world = World.Of(log: log);

        RecalculationPass pass = await world.Passing(RecalculationTrigger.TunerConfigurationChanged);

        Assert.Null(pass.Applied);
        Assert.DoesNotContain(log.Entries, entry => entry.ContainsKey("Milliseconds"));
    }

    [Fact]
    public async Task StartingTheServiceDoesNotWaitForTheSweepItAsksFor()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"));
        world.Seating.Hold = new TaskCompletionSource();

        Task starting = world.Recalculating.StartAsync(Cancel);

        await world.Seating.Arrived.Task.WaitAsync(Eventually.Patience);

        Assert.True(starting.IsCompleted, "starting the service returned before the sweep it asked for finished");
        Assert.Empty(world.Reservations.Held);

        world.Seating.Hold.SetResult();

        await Eventually.Happens(
            () => world.Reservations.Held.Count is 1,
            "the sweep that starting did not wait for still landed");

        await world.Stopping();
    }

    [Fact]
    public async Task TwoPassesAreNeverInTheLedgerAtOnce()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"));
        world.Seating.Hold = new TaskCompletionSource();

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        Task<RecalculationPass> first = world.Passing();

        await world.Seating.Arrived.Task.WaitAsync(Eventually.Patience);

        var refused = new List<RecalculationPass>();

        for (int attempt = 0; attempt < 7; attempt++)
        {
            world.Recalculating.Nudge(RecalculationTrigger.TunerConfigurationChanged);
            refused.Add(await world.Passing());
        }

        world.Seating.Hold.SetResult();

        RecalculationPass ran = await first.WaitAsync(Eventually.Patience);

        Assert.True(ran.Ran);
        Assert.Equal(1, world.Seating.Most);
        Assert.All(refused, pass => Assert.Equal(RecalculationRefusal.OneIsAlreadyRunning, pass.Refusal));
    }

    [Fact]
    public async Task ThePassThatWasRefusedRunsOnceTheOneBeforeItHasFinished()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"));
        world.Seating.Hold = new TaskCompletionSource();

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        Task<RecalculationPass> first = world.Passing();

        await world.Seating.Arrived.Task.WaitAsync(Eventually.Patience);

        world.Recalculating.Nudge(RecalculationTrigger.TunerConfigurationChanged);

        Assert.Equal(RecalculationRefusal.OneIsAlreadyRunning, (await world.Passing()).Refusal);

        world.Seating.Hold.SetResult();
        await first.WaitAsync(Eventually.Patience);

        world.Seating.Hold = null;

        RecalculationPass after = await world.Passing();

        Assert.True(after.Ran);
        Assert.Equal([RecalculationTrigger.TunerConfigurationChanged], after.Answering);
        Assert.Equal(1, world.Seating.Most);
        Assert.True(world.Seating.Entered > 1, "the pass that was turned away later ran on its own");
    }

    [Fact]
    public async Task ATriggerThatChangesNothingAsksForNoPassAtAll()
    {
        using World world = World.Of();

        world.Recalculating.Nudge(RecalculationTrigger.TunerFaulted);
        world.Recalculating.Nudge(RecalculationTrigger.ReservationChanged);

        RecalculationPass pass = await world.Passing();

        Assert.Equal(RecalculationRefusal.NothingAsked, pass.Refusal);
        Assert.Equal(0, world.Seating.Entered);
    }

    [Fact]
    public async Task ATriggerThatChangesTheSeatsAsksForAPassThatSettlesTheAllocation()
    {
        using World world = World.Of();

        world.Recalculating.Nudge(RecalculationTrigger.TunerConfigurationChanged);

        RecalculationPass pass = await world.Passing();

        Assert.True(pass.Ran);
        Assert.Equal(RecalculationReach.Settle, pass.Reach);
        Assert.Null(pass.Applied);
        Assert.Null(pass.Reconciled);
        Assert.NotNull(pass.Settled);
        Assert.Equal(1, world.Seating.Entered);
    }

    [Fact]
    public async Task AGuideThatChangedHasTheReservationsStillAheadHeldAgainstIt()
    {
        using World world = World.Of();

        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);

        RecalculationPass pass = await world.Passing();

        Assert.True(pass.Ran);
        Assert.Equal(RecalculationReach.Increment, pass.Reach);
        Assert.NotNull(pass.Reconciled);
    }

    [Fact]
    public async Task BrRd010APassMovesAReservationOntoThePrimaryOfItsMovedBroadcastBeforeTheRulesAreRead()
    {
        using World world = World.Of();
        Programme suppressed = Programme.Rehydrate(
            new ProgrammeId(new NetworkId(Network), new ServiceId(Listed), new EventId(1)),
            new TransportStreamId(Carried),
            Now.AddHours(2),
            Now.AddHours(3),
            "moved",
            "a summary",
            false,
            Now,
            related: [new RelatedProgramme(Network, Listed + 1, 2, RelationKind.Moved)]);
        Programme primary = Programme.Rehydrate(
            new ProgrammeId(new NetworkId(Network), new ServiceId(Listed + 1), new EventId(2)),
            new TransportStreamId(Carried),
            Now.AddHours(2),
            Now.AddHours(3),
            "moved",
            "a summary",
            false,
            Now,
            running: ProgrammeRunning.Running);
        world.Guide(suppressed, primary);
        Reservation booked = Standing(suppressed);
        world.Reservations.Standing(booked);

        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        RecalculationPass pass = await world.Passing();

        Assert.Empty(pass.Faults);
        Assert.Equal([booked.Id], pass.Regrouped!.Retargeted);
        Assert.Equal(Listed + 1, booked.ServiceId.Value);
    }

    [Fact(DisplayName = "a pass writes one line for each reservation a rule made, naming the reservation and the rule")]
    public async Task APassWritesALineForEachReservationARuleMade()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        Rule rule = Written("keyword=hill");
        world.Rules.Rules.Add(rule);
        world.Guide(Broadcast(1, "hill walking"));

        await world.Passing(RecalculationTrigger.RulesChanged);

        Reservation made = Assert.Single(world.Reservations.Held);
        WrittenLine line = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Null(line.Thrown);
        Assert.StartsWith("Reservation ", line.Text, StringComparison.Ordinal);
        Assert.Contains("was made by rule", line.Text, StringComparison.Ordinal);
        Assert.Equal(made.Id.Value, line.Value("Reservation"));
        Assert.Equal(rule.Id.Value, line.Value("Rule"));
    }

    [Fact(DisplayName = "a pass that changes nothing keeps no line: what it counted is said at debug only")]
    public async Task APassThatChangesNothingKeepsNoLine()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "river fishing"));

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        Assert.True(pass.Ran);
        Assert.Empty(log.Kept);
        Assert.Single(log.At(LogLevel.Debug), line => line.Value("Milliseconds") is not null);
    }

    [Fact(DisplayName = "a reservation a rule let go is written down with the reservation and the rule")]
    public async Task AReservationARuleLetGoIsWrittenDown()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        Rule rule = Written("keyword=hill");
        world.Rules.Rules.Add(rule);
        world.Visited();
        Reservation held = Standing(Broadcast(1, "hill walking"), rule.Id);
        world.Reservations.Standing(held);

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        WrittenLine line = Assert.Single(log.Kept, said => said.Text.Contains("was withdrawn", StringComparison.Ordinal));

        Assert.Single(pass.Applied!.Withdrawn);
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(held.Id.Value, line.Value("Reservation"));
        Assert.Equal(rule.Id.Value, line.Value("Rule"));
    }

    [Fact(DisplayName = "a rule whose query cannot be read is written down as switched off, once, as a warning that names it")]
    public async Task ARuleSwitchedOffBecauseItsQueryCannotBeReadIsWrittenDown()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        Rule unreadable = Written("keyword=h");
        world.Rules.Rules.Add(unreadable);
        world.Guide(Broadcast(1, "hill walking"));

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        WrittenLine line = Assert.Single(log.Kept);

        Assert.Equal([unreadable.Id], [.. pass.Applied!.TurnedOff.Select(rule => rule.Id)]);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Null(line.Thrown);
        Assert.Contains("was switched off", line.Text, StringComparison.Ordinal);
        Assert.Equal(unreadable.Id.Value, line.Value("Rule"));
        Assert.Equal("a rule", line.Value("Name"));
    }

    [Fact(DisplayName = "a reservation whose window closed with nothing recorded is written down as a warning that names it and says which way it went")]
    public async Task AReservationNothingRecordedIsWrittenDownInTheLogToo()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        Reservation gone = Passed(Now.AddHours(-2), Now.AddMinutes(-30));
        world.Reservations.Standing(gone);

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();

        WrittenLine line = Assert.Single(log.Kept);

        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Null(line.Thrown);
        Assert.Contains("was not recorded", line.Text, StringComparison.Ordinal);
        Assert.Equal(gone.Id.Value, line.Value("Reservation"));
        Assert.Equal(ReservationOutcomeKind.Missed, line.Value("Kind"));
    }

    [Fact(DisplayName = "a pass that cannot count the tuners says once that settling was put off and how many reservations the rules could not make")]
    public async Task APassThatCannotCountTheTunersSaysSettlingWasPutOff()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        world.Seating.CannotBeCounted = true;
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"), Broadcast(2, "hillside"));

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        WrittenLine putOff = Assert.Single(log.Kept, line => line.Text.StartsWith("Settling the allocation was put off", StringComparison.Ordinal));
        WrittenLine notMade = Assert.Single(log.Kept, line => line.Value("Refused") is not null);

        Assert.Equal(SchedulingRefusal.CapacityUnknown, pass.Settled!.Refusal);
        Assert.Equal(2, log.Kept.Count);
        Assert.Equal(LogLevel.Warning, putOff.Level);
        Assert.Equal(SchedulingRefusal.CapacityUnknown, putOff.Value("Refusal"));
        Assert.Equal(LogLevel.Warning, notMade.Level);
        Assert.Equal(2, notMade.Value("Refused"));
    }

    [Fact(DisplayName = "passes that go on being unable to count the tuners warn once, and the pass that settles the allocation again says so")]
    public async Task PassesThatGoOnBeingUnableToCountTheTunersWarnOnceAndTheReturnIsWrittenDown()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        world.Seating.CannotBeCounted = true;
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"), Broadcast(2, "hillside"));

        await world.Passing(RecalculationTrigger.RulesChanged);
        await world.Passing(RecalculationTrigger.RulesChanged);
        await world.Passing(RecalculationTrigger.PeriodicReconciliation);

        Assert.Equal(2, log.Kept.Count);
        Assert.Equal(2, log.At(LogLevel.Debug).Count(line => line.Text.StartsWith("Settling the allocation was put off", StringComparison.Ordinal)));
        Assert.Contains(log.At(LogLevel.Debug), line => line.Value("Refused") is 2);

        world.Seating.CannotBeCounted = false;

        await world.Passing(RecalculationTrigger.RulesChanged);
        await world.Passing(RecalculationTrigger.RulesChanged);

        WrittenLine back = Assert.Single(log.Saying("The allocation is settled again"));

        Assert.Equal(LogLevel.Information, back.Level);
        Assert.Null(back.Thrown);
        Assert.Equal(2, log.At(LogLevel.Warning).Count);

        world.Seating.CannotBeCounted = true;

        await world.Passing(RecalculationTrigger.PeriodicReconciliation);

        Assert.Equal(2, log.Saying("Settling the allocation was put off").Count(line => line.Level is LogLevel.Warning));
    }

    [Fact(DisplayName = "a stage that throws is written down once, as an error that carries the exception")]
    public async Task AStageThatThrowsIsWrittenDownOnceWithTheException()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        var thrown = new InvalidOperationException("the guide would not answer");
        world.Programmes.Throws = thrown;

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        WrittenLine line = Assert.Single(log.Kept);

        Assert.Equal([RecalculationStage.Rules], [.. pass.Faults.Select(fault => fault.Stage)]);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Same(thrown, line.Thrown);
    }

    [Fact(DisplayName = "the rules stage that throws names the revision the guide is read from again")]
    public async Task TheRulesStageThatThrowsNamesTheRevisionTheGuideIsReadFromAgain()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        world.Guide(Broadcast(1, "made-up walking", revision: 7));

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();
        world.Programmes.Throws = new InvalidOperationException("the guide would not answer");
        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        await world.Passing();

        WrittenLine failed = Assert.Single(
            log.Starting("Reading the rules against the guide"),
            line => line.Level is LogLevel.Error);

        Assert.Equal(7L, failed.Value("Revision"));
        Assert.Contains("the guide is read from 7 again", failed.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a stage that goes on throwing the same way is one error, then debug, and the pass in which it works again says so once")]
    public async Task AStageThatGoesOnThrowingTheSameWayIsOneErrorAndItsReturnOneLine()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        world.Programmes.Throws = new InvalidOperationException("the guide would not answer");

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();
        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();
        world.Programmes.Throws = null;
        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();

        WrittenLine[] rules = [.. log.Starting("Reading the rules against the guide")];

        Assert.Equal([LogLevel.Error, LogLevel.Debug, LogLevel.Information], rules.Select(line => line.Level));
        Assert.Contains("so the guide is read from 0 again", rules[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Kept, line => line.Text.Contains("unaffected", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a reservation moved onto the primary of its moved broadcast is written down by its id")]
    public async Task AReservationMovedOntoThePrimaryOfItsMovedBroadcastIsWrittenDown()
    {
        WrittenLines log = new();
        using World world = World.Of(log: log);
        Programme suppressed = Programme.Rehydrate(
            new ProgrammeId(new NetworkId(Network), new ServiceId(Listed), new EventId(1)),
            new TransportStreamId(Carried),
            Now.AddHours(2),
            Now.AddHours(3),
            "moved",
            "a summary",
            false,
            Now,
            related: [new RelatedProgramme(Network, Listed + 1, 2, RelationKind.Moved)]);
        Programme primary = Programme.Rehydrate(
            new ProgrammeId(new NetworkId(Network), new ServiceId(Listed + 1), new EventId(2)),
            new TransportStreamId(Carried),
            Now.AddHours(2),
            Now.AddHours(3),
            "moved",
            "a summary",
            false,
            Now,
            running: ProgrammeRunning.Running);
        world.Guide(suppressed, primary);
        Reservation booked = Standing(suppressed);
        world.Reservations.Standing(booked);

        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        RecalculationPass pass = await world.Passing();

        WrittenLine line = Assert.Single(log.Kept, said => said.Text.Contains("was moved onto the listing", StringComparison.Ordinal));

        Assert.Equal([booked.Id], pass.Regrouped!.Retargeted);
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(booked.Id.Value, line.Value("Reservation"));
    }

    [Fact]
    public async Task AnIncrementReadsFromWhereTheSweepBeforeItStopped()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking", revision: 7));

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();

        Assert.Equal([0], world.Programmes.AskedFrom);

        world.Guide(Broadcast(2, "hill running", revision: 9));

        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        RecalculationPass second = await world.Passing();

        Assert.Equal(RecalculationReach.Increment, second.Reach);
        Assert.Equal([0, 7], world.Programmes.AskedFrom);

        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        await world.Passing();

        Assert.Equal([0, 7, 9], world.Programmes.AskedFrom);
    }

    [Fact]
    public async Task AnIncrementWhoseRulesThrewReadsFromTheSamePlaceAgain()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking", revision: 7));

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        await world.Passing();

        world.Programmes.Throws = new InvalidOperationException("the guide would not answer");
        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        await world.Passing();

        world.Programmes.Throws = null;
        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        await world.Passing();

        Assert.Equal([0, 7, 7], world.Programmes.AskedFrom);
    }

    [Fact]
    public async Task TheAllocationIsStillSettledWhenReadingTheRulesThrows()
    {
        using World world = World.Of();
        world.Reservations.Standing(Standing(Broadcast(1, "hill walking")));
        world.Programmes.Throws = new InvalidOperationException("the guide would not answer");

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        Assert.Equal([RecalculationStage.Rules], [.. pass.Faults.Select(fault => fault.Stage)]);
        Assert.NotNull(pass.Recorded);
        Assert.Null(pass.Applied);
        Assert.NotNull(pass.Settled);
        Assert.True(pass.Settled.Settled);
        Assert.Equal(1, world.Write.Committed);
    }

    [Fact]
    public async Task TheRulesAreStillReadWhenSettlingTheAllocationThrows()
    {
        using World world = World.Of(seatingThrows: true);

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        Assert.Equal([RecalculationStage.Scheduling], [.. pass.Faults.Select(fault => fault.Stage)]);
        Assert.NotNull(pass.Recorded);
        Assert.NotNull(pass.Applied);
        Assert.Null(pass.Settled);
    }

    [Fact]
    public async Task APassThatFaultedDoesNotStopTheOneAfterIt()
    {
        using World world = World.Of();
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"));
        world.Programmes.Throws = new InvalidOperationException("the guide would not answer");

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);

        Assert.NotEmpty((await world.Passing()).Faults);

        world.Programmes.Throws = null;
        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);

        RecalculationPass after = await world.Passing();

        Assert.Empty(after.Faults);
        Assert.Single(world.Reservations.Held);
    }

    [Fact]
    public async Task AProgrammeThatVanishedTakesItsReservationWithItWhenTheWholeGuideIsSwept()
    {
        using World world = World.Of();
        Rule rule = Written("keyword=hill");
        world.Rules.Rules.Add(rule);
        world.Visited();
        world.Reservations.Standing(Standing(Broadcast(1, "hill walking"), rule.Id));

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        Assert.Equal(RecalculationReach.Everything, pass.Reach);
        Assert.Single(pass.Applied!.Withdrawn);
        Assert.Empty(world.Reservations.Held);
    }

    [Fact]
    public async Task AProgrammeThatVanishedKeepsItsReservationWhenOnlyWhatArrivedIsRead()
    {
        using World world = World.Of();
        Rule rule = Written("keyword=hill");
        world.Rules.Rules.Add(rule);
        world.Visited();
        world.Reservations.Standing(Standing(Broadcast(1, "hill walking"), rule.Id));

        world.Recalculating.Nudge(RecalculationTrigger.ProgrammesChanged);
        RecalculationPass pass = await world.Passing();

        Assert.Equal(RecalculationReach.Increment, pass.Reach);
        Assert.Empty(pass.Applied!.Withdrawn);
        Assert.Single(world.Reservations.Held);
    }

    [Fact]
    public async Task TheLoopAnswersANudgeLongBeforeTheWaitBetweenReconciliationsIsUp()
    {
        using World world = World.Of();

        await world.Starting();

        await Eventually.Happens(
            () => world.Seating.Entered is 1,
            "the sweep the app asks for on start settled the allocation once");

        world.Recalculating.Nudge(RecalculationTrigger.TunerConfigurationChanged);

        await Eventually.Happens(
            () => world.Seating.Entered is 2,
            "the loop was woken by the nudge, an hour before the wait it was sitting on would have come due");

        Assert.Equal([0], world.Programmes.AskedFrom);

        await world.Stopping();
    }

    [Fact]
    public async Task TheLoopAsksForAReconciliationNobodyNudgedItFor()
    {
        using World world = World.Of(rushed: true);
        world.Rules.Rules.Add(Written("keyword=hill"));
        world.Guide(Broadcast(1, "hill walking"));

        await world.Starting();

        await Eventually.Happens(
            () => world.Programmes.AskedFrom.Count >= 2,
            "the loop never read the guide again on a wait of its own");

        await world.Stopping();
    }

    [Fact]
    public async Task APassAskedForWithATriggerAnswersForThatTriggerAndNotForNothing()
    {
        using World world = World.Of();

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        Assert.True(pass.Ran);
        Assert.Equal([RecalculationTrigger.RulesChanged], pass.Answering);
        Assert.Equal(RecalculationReach.Everything, pass.Reach);
        Assert.NotNull(pass.Applied);
    }

    [Fact]
    public async Task APassAskedForWithATriggerAnswersForItEvenWhenSomebodyElseJustEmptiedTheAsking()
    {
        using World world = World.Of();

        world.Recalculating.Nudge(RecalculationTrigger.SelectedChannelChanged);

        Assert.Equal(RecalculationReach.Settle, (await world.Passing()).Reach);

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        Assert.True(pass.Ran);
        Assert.Equal([RecalculationTrigger.RulesChanged], pass.Answering);
        Assert.NotNull(pass.Applied);
    }

    [Fact]
    public async Task APassAskedForWithATriggerCarriesWhatWasAlreadyOnTheBooksAsWell()
    {
        using World world = World.Of();

        world.Recalculating.Nudge(RecalculationTrigger.SelectedChannelChanged);

        RecalculationPass pass = await world.Passing(RecalculationTrigger.RulesChanged);

        Assert.Equal(
            [RecalculationTrigger.RulesChanged, RecalculationTrigger.SelectedChannelChanged],
            [.. pass.Answering.Order()]);
    }

    [Fact]
    public async Task ATriggerTurnedAwayBecauseAPassIsWalkingIsAnsweredByTheNextPass()
    {
        using World world = World.Of();
        world.Seating.Hold = new TaskCompletionSource();

        world.Recalculating.Nudge(RecalculationTrigger.SelectedChannelChanged);
        Task<RecalculationPass> walking = world.Passing();

        await world.Seating.Arrived.Task.WaitAsync(Eventually.Patience);

        RecalculationPass refused = await world.Passing(RecalculationTrigger.RulesChanged);

        world.Seating.Hold.SetResult();
        await walking;
        world.Seating.Hold = null;

        RecalculationPass after = await world.Passing();

        Assert.Equal(RecalculationRefusal.OneIsAlreadyRunning, refused.Refusal);
        Assert.Equal([RecalculationTrigger.RulesChanged], after.Answering);
        Assert.NotNull(after.Applied);
    }

    private static Rule Written(string query, int priority = 10, int identifier = 1)
        => Rule.Draft(
            new RuleId(new Guid($"{identifier:x8}-0000-0000-0000-000000000000")),
            "a rule",
            new RuleQuery(query),
            new Priority(priority),
            enabled: true,
            Margin.None,
            Margin.None,
            Now.AddDays(-30));

    [Fact]
    public async Task AReservationNothingRecordedIsWrittenDownOnceItsWindowHasClosed()
    {
        using World world = World.Of();
        Reservation gone = Passed(Now.AddHours(-2), Now.AddMinutes(-30));
        Reservation running = Passed(Now.AddHours(-1), Now.AddHours(1));
        world.Reservations.Standing(gone, running);

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        Assert.Empty(pass.Faults);
        Assert.NotNull(pass.Recorded);
        Assert.Equal(
            [new ReservationOutcomeRecord(gone.Id, ReservationOutcomeKind.Missed)],
            pass.Recorded.Recorded);
        Assert.Equal(ReservationState.Missed, gone.State);
        Assert.Equal(ReservationState.Scheduled, running.State);
        Assert.Equal(ReservationOutcomeKind.Missed, Assert.Single(world.Outcomes.Held).Kind);
    }

    [Fact]
    public async Task TheSeatAReservationNobodyRecordedWasHoldingIsFreedInTheSamePass()
    {
        using World world = World.Of();
        Reservation first = Passed(Now.AddHours(-2), Now.AddMinutes(-30), 2001, 21);
        Reservation second = Passed(Now.AddHours(-2), Now.AddMinutes(-30), 2002, 22);
        Reservation running = Passed(Now.AddHours(-1), Now.AddHours(1), 2003, 23);
        world.Tuning.Answer(2001, TuningParameters.Terrestrial(21));
        world.Tuning.Answer(2002, TuningParameters.Terrestrial(22));
        world.Tuning.Answer(2003, TuningParameters.Terrestrial(23));
        world.Reservations.Standing(first, second, running);

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        Assert.NotNull(pass.Settled);
        Assert.True(pass.Settled.Settled);
        Assert.Equal(ReservationState.Missed, first.State);
        Assert.Equal(ReservationState.Missed, second.State);
        Assert.Equal(ReservationState.Scheduled, running.State);
    }

    [Fact]
    public async Task TheAllocationIsStillSettledWhenWritingDownWhatBecameOfAReservationThrows()
    {
        using World world = World.Of();
        world.Reservations.Standing(Passed(Now.AddHours(-2), Now.AddMinutes(-30)));
        world.Outcomes.Throws = new InvalidOperationException("the ledger would not take the row");

        world.Recalculating.Nudge(RecalculationTrigger.AppStarted);
        RecalculationPass pass = await world.Passing();

        Assert.Equal([RecalculationStage.Outcomes], [.. pass.Faults.Select(fault => fault.Stage)]);
        Assert.Null(pass.Recorded);
        Assert.NotNull(pass.Settled);
        Assert.True(pass.Settled.Settled);
    }

    private static Reservation Passed(DateTime opens, DateTime closes, int service = Listed, int channel = 0)
        => Reservation.Rehydrate(
            ReservationId.New(),
            new ProgrammeRef(
                new NetworkId(Network),
                new ServiceId(service),
                new EventId(channel is 0 ? Guid.NewGuid().GetHashCode() & 0xFFFF : channel),
                opens),
            null,
            Priority.Default,
            opens,
            closes,
            true,
            Margin.None,
            Margin.None,
            new ProgrammeSnapshot(
                "A programme",
                "a summary",
                string.Empty,
                [],
                Now,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            ReservationState.Scheduled,
            null,
            null,
            false,
            [],
            false,
            null,
            false,
            null,
            Now);

    private static Programme Broadcast(int carried, string name, long revision = 1)
        => Programme.Rehydrate(
            new ProgrammeId(new NetworkId(Network), new ServiceId(Listed), new EventId(carried)),
            new TransportStreamId(Carried),
            Now.AddHours(2),
            Now.AddHours(3),
            name,
            "a summary",
            false,
            Now,
            revision: revision);

    private static Reservation Standing(Programme programme, RuleId? ruleId = null)
        => Reservation.Rehydrate(
            ReservationId.New(),
            new ProgrammeRef(programme.NetworkId, programme.ServiceId, programme.EventId, programme.StartsAt),
            ruleId,
            Priority.Default,
            programme.StartsAt,
            programme.StartsAt.AddHours(1),
            true,
            Margin.None,
            Margin.None,
            new ProgrammeSnapshot(
                programme.Name,
                programme.Summary,
                string.Empty,
                [],
                Now,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            ReservationState.Scheduled,
            null,
            null,
            false,
            [],
            false,
            null,
            false,
            null,
            Now);

    private sealed class World : IDisposable
    {
        private readonly ServiceProvider provider;

        private World(bool seatingThrows, bool rushed, ILoggerProvider? log)
        {
            Write = new WatchedWrite();
            Outcomes = new HeldOutcomes(Write);
            Reservations = new HeldReservations(Write, Outcomes);
            Programmes = new WatchedProgrammes();
            Streams = new CountedStreams(
                [
                    new BroadcastStream(
                        new NetworkId(Network),
                        new TransportStreamId(Carried),
                        TuningParameters.Terrestrial(27),
                        [new ServiceId(Listed)]),
                ]);
            Seating = new GatedSeating(
                new TunerCapacity(
                    [
                        new TunerSeat("first", BroadcastReception.Of(TunerKind.Terrestrial), Faulted: false),
                        new TunerSeat("second", BroadcastReception.Of(TunerKind.Terrestrial), Faulted: false),
                    ],
                    []),
                seatingThrows);
            Tuning = new TuningByService
            {
                Otherwise = TuningResolution.Tunable(
                    new CandidateChannelId(Guid.NewGuid()),
                    TuningParameters.Terrestrial(27),
                    impaired: false),
            };

            var services = new ServiceCollection();
            services.AddLogging(logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);

                if (log is not null)
                {
                    logging.AddProvider(log);
                }
            });
            services.AddSingleton<TimeProvider>(new Fixtures.Reservations.FixedClock(Now));
            services.AddSingleton<IRuleRepository>(Rules);
            services.AddSingleton<IProgrammeRepository>(Programmes);
            services.AddSingleton<IReservationRepository>(Reservations);
            services.AddSingleton<IReservationOutcomeRepository>(Outcomes);
            services.AddSingleton<IRecordingRepository>(new Fixtures.Recordings.HeldRecordings());
            services.AddSingleton<IStreamVisitRepository>(Visits);
            services.AddSingleton<ICollectionEpochRepository>(new HeldEpochs());
            services.AddSingleton<IBroadcastStreamDirectory>(Streams);
            services.AddSingleton<IBroadcastServiceRepository>(Services);
            services.AddSingleton<ITunerCapacityDirectory>(Seating);
            services.AddSingleton<IServiceTuningDirectory>(Tuning);
            services.AddSingleton<IAtomicWrite>(Write);
            services.AddSingleton<IAppEventPublisher>(new SilentEvents());
            services.AddSingleton<IReservationRecordingContract>(new HeldClaims());
            services.AddSingleton<IAppEventPublisher>(new SilentEvents());
            services.AddSingleton(RollingHorizon.Default);
            services.AddSingleton(new RuleApplicationSettings());
            services.AddSingleton(new ReservationOutcomeSettings());
            services.AddScoped<ProgrammeSearchScopeDomainService>();
            services.AddSingleton<TroublesAlreadyTold>();
            services.AddScoped<RuleMatcher>();
            services.AddScoped<ReservationOutcomeDomainService>();
            services.AddScoped<ReservationSchedulingService>();
            services.AddScoped<ReservationOutcomeService>();
            services.AddScoped<ReservationGuideService>();
            services.AddScoped<BroadcastGroupDomainService>();
            services.AddScoped<BroadcastGroupService>();
            services.AddScoped<RuleWithdrawalDomainService>();
            services.AddScoped<RuleTakingDomainService>();
            services.AddScoped<RuleApplicationService>();

            provider = services.BuildServiceProvider();

            Recalculating = new ReservationRecalculationHostedService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                new RecalculationSettings
                {
                    BeforeFirstPass = TimeSpan.FromMilliseconds(1),
                    BetweenReconciliations = TimeSpan.FromHours(1),
                },
                rushed ? new RushedClock(Now) : new Fixtures.Reservations.FixedClock(Now),
                provider.GetRequiredService<ILogger<ReservationRecalculationHostedService>>());
        }

        public HeldRules Rules { get; } = new();

        public WatchedProgrammes Programmes { get; }

        public HeldReservations Reservations { get; }

        public HeldOutcomes Outcomes { get; }

        public HeldStreamVisits Visits { get; } = new();

        public CountedStreams Streams { get; }

        public CountedServices Services { get; } = new();

        public WatchedWrite Write { get; }

        public GatedSeating Seating { get; }

        public TuningByService Tuning { get; }

        public ReservationRecalculationHostedService Recalculating { get; }

        public static World Of(bool seatingThrows = false, bool rushed = false, ILoggerProvider? log = null)
            => new(seatingThrows, rushed, log);

        public Task<RecalculationPass> Passing()
            => Recalculating.RunAsync(CancellationToken.None).WaitAsync(Eventually.Patience);

        public Task<RecalculationPass> Passing(RecalculationTrigger asking)
            => Recalculating.RunAsync(asking, CancellationToken.None).WaitAsync(Eventually.Patience);

        public Task Starting()
            => Recalculating.StartAsync(CancellationToken.None).WaitAsync(Eventually.Patience);

        public Task Stopping()
            => Recalculating.StopAsync(CancellationToken.None).WaitAsync(Eventually.Patience);

        public void Guide(params Programme[] programmes) => Programmes.Held.AddRange(programmes);

        public void Visited()
            => Visits.Visits.Add(StreamVisit.Record(
                new NetworkId(Network),
                new TransportStreamId(Carried),
                VisitOutcome.Complete,
                Now.AddHours(-1),
                TimeSpan.FromSeconds(30)));

        public void Dispose()
        {
            Recalculating.Dispose();
            provider.Dispose();
        }
    }
}

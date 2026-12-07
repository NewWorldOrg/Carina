using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Reservations;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Reservations;

[Trait("Category", "Unit")]
public sealed class ReservationSchedulingServiceTests
{
    private static readonly DateTime Now = ReservationFixtures.Now;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly TuningParameters Terrestrial27 = TuningParameters.Terrestrial(27);

    private static readonly TuningParameters Terrestrial29 = TuningParameters.Terrestrial(29);

    [Fact]
    public async Task MakingAReservationTellsTheScreensTheReservationsMoved()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        SilentEvents events = new();

        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), events)
            .CreateAsync(ReservationFixtures.Planned(), Cancel);

        Assert.Equal([AppEventName.Reservations], events.Signalled);
    }

    [Theory]
    [InlineData(ReservationMove.Keep)]
    [InlineData(ReservationMove.Cancel)]
    public async Task RevisingAReservationTellsTheScreensTheReservationsMoved(ReservationMove move)
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        SilentEvents events = new();

        Reservation standing = ReservationFixtures.Planned();
        ledger.Standing(standing);

        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), events)
            .ReviseAsync(standing, new ReservationRevision { Priority = new Priority(30), Move = move }, Cancel);

        Assert.Equal([AppEventName.Reservations], events.Signalled);
    }

    [Fact]
    public async Task ARecalculationThatLeavesEveryReservationWhereItWasTellsTheScreensNothing()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        SilentEvents events = new();

        ReservationSchedulingService scheduler =
            Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), events);

        await scheduler.CreateAsync(ReservationFixtures.Planned(), Cancel);
        events.Signalled.Clear();

        await scheduler.RecalculateAsync(Cancel);
        await scheduler.RecalculateAsync(Cancel);

        Assert.Empty(events.Signalled);
    }

    [Fact]
    public async Task ARecalculationThatMovesAReservationToContendedTellsTheScreens()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);
        SilentEvents events = new();

        Reservation kept = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation lost = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ledger.Standing(kept, lost);

        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial, TunerKind.Terrestrial), events)
            .RecalculateAsync(Cancel);

        Assert.Equal(ReservationState.Scheduled, lost.State);
        events.Signalled.Clear();

        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), events).RecalculateAsync(Cancel);

        Assert.Equal(ReservationState.Conflict, lost.State);
        Assert.Equal([AppEventName.Reservations], events.Signalled);
    }

    [Fact]
    public async Task ANewReservationIsSettledAndWrittenInOneTurn()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        Reservation planned = ReservationFixtures.Planned();
        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(planned, Cancel);

        Assert.True(run.Settled);
        Assert.Equal(AllocationVerdict.Secured, run.Plan.For(planned.Id).Verdict);
        Assert.Equal(ReservationState.Scheduled, planned.State);
        Assert.Equal(1, write.Committed);
        Assert.Equal(0, write.RolledBack);
        Assert.Contains($"add {planned.Id.Value}", ledger.Wrote);
        Assert.Empty(ledger.WroteOutsideAWrite);
    }

    [Fact]
    public async Task TheOneThatLosesTheOnlySeatIsWrittenAsContended()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        Reservation kept = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation lost = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial));
        await scheduler.CreateAsync(kept, Cancel);
        SchedulingRun run = await scheduler.CreateAsync(lost, Cancel);

        Assert.True(run.Settled);
        Assert.Equal(ReservationState.Scheduled, kept.State);
        Assert.Equal(ReservationState.Conflict, lost.State);
        Assert.Equal([kept.Id], run.Plan.For(lost.Id).Instead);
    }

    [Fact]
    public async Task RaisingAPriorityNamesTheReservationThatLostItsSeatToIt()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        (Reservation kept, Reservation lost) = await TwoAfterOneSeatAsync(ledger, write);

        SchedulingRun run = await OneSeat(ledger, write)
            .ReviseAsync(lost, new ReservationRevision { Priority = new Priority(30) }, Cancel);

        Assert.Equal(ReservationState.Scheduled, lost.State);
        Assert.Equal(ReservationState.Conflict, kept.State);
        Assert.Equal([kept.Id], run.Displaced);
    }

    [Fact]
    public async Task AReservationThatGivesUpItsOwnSeatIsNotNamedAsDisplaced()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        (Reservation kept, Reservation lost) = await TwoAfterOneSeatAsync(ledger, write);

        SchedulingRun run = await OneSeat(ledger, write)
            .ReviseAsync(kept, new ReservationRevision { Priority = new Priority(5) }, Cancel);

        Assert.Equal(ReservationState.Conflict, kept.State);
        Assert.Equal(ReservationState.Scheduled, lost.State);
        Assert.Empty(run.Displaced);
    }

    [Fact]
    public async Task ANewReservationThatTakesTheSeatNamesTheOneItTookItFrom()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        ReservationSchedulingService scheduler = OneSeat(ledger, write);

        Reservation standing = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(10));
        Reservation arriving = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(50));

        await scheduler.CreateAsync(standing, Cancel);
        SchedulingRun run = await scheduler.CreateAsync(arriving, Cancel);

        Assert.Equal(ReservationState.Conflict, standing.State);
        Assert.Equal([standing.Id], run.Displaced);
    }

    [Fact]
    public async Task ANewReservationThatLosesTheContestDisplacesNobodyAndIsNotNamedItself()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);

        ReservationSchedulingService scheduler = OneSeat(ledger, write);

        Reservation standing = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation arriving = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        await scheduler.CreateAsync(standing, Cancel);
        SchedulingRun run = await scheduler.CreateAsync(arriving, Cancel);

        Assert.Equal(ReservationState.Scheduled, standing.State);
        Assert.Equal(ReservationState.Conflict, arriving.State);
        Assert.Empty(run.Displaced);
    }

    [Fact]
    public async Task ARecalculationThatTakesASeatAwayNamesWhoLostIt()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = TwoServices();

        Reservation kept = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation lost = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ledger.Standing(kept, lost);
        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial, TunerKind.Terrestrial))
            .RecalculateAsync(Cancel);

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .RecalculateAsync(Cancel);

        Assert.Equal([lost.Id], run.Displaced);
    }

    [Fact(DisplayName = "a reservation that loses its tuner is written down once as a warning that names it, and one that gets a tuner back as a line of its own")]
    public async Task AReservationThatLosesItsTunerAndGetsItBackIsWrittenDownEachTime()
    {
        WrittenLines log = new();
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = TwoServices();

        Reservation kept = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation lost = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ledger.Standing(kept, lost);
        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial, TunerKind.Terrestrial), log)
            .RecalculateAsync(Cancel);

        Assert.Empty(log.Everything);

        ReservationSchedulingService narrowed = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), log);
        await narrowed.RecalculateAsync(Cancel);
        await narrowed.RecalculateAsync(Cancel);

        WrittenLine fell = Assert.Single(log.Everything);

        Assert.Equal(LogLevel.Warning, fell.Level);
        Assert.Null(fell.Thrown);
        Assert.Equal(lost.Id.Value, fell.Value("Reservation"));
        Assert.Contains("stands contended", fell.Text, StringComparison.Ordinal);

        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial, TunerKind.Terrestrial), log)
            .RecalculateAsync(Cancel);

        WrittenLine seated = Assert.Single(log.Everything, line => line.Level is LogLevel.Information);

        Assert.Equal(2, log.Everything.Count);
        Assert.Equal(lost.Id.Value, seated.Value("Reservation"));
        Assert.Contains("has a tuner to record on again", seated.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a reservation left with nowhere to tune is written down once as a warning that names it, and once more when it can be tuned again")]
    public async Task AReservationLeftWithNowhereToTuneIsWrittenDownAndSoIsItsReturn()
    {
        WrittenLines log = new();
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, TuningResolution.Refused(TuningRefusal.NoSuchService));

        Reservation planned = ReservationFixtures.Planned();
        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), log);
        await scheduler.CreateAsync(planned, Cancel);
        await scheduler.RecalculateAsync(Cancel);

        WrittenLine nowhere = Assert.Single(log.Everything);

        Assert.Equal(LogLevel.Warning, nowhere.Level);
        Assert.Null(nowhere.Thrown);
        Assert.Equal(planned.Id.Value, nowhere.Value("Reservation"));
        Assert.Contains("has nowhere to tune", nowhere.Text, StringComparison.Ordinal);

        directory.Answer(1024, Terrestrial27);
        await scheduler.RecalculateAsync(Cancel);
        await scheduler.RecalculateAsync(Cancel);

        WrittenLine back = Assert.Single(log.Everything, line => line.Level is LogLevel.Information);

        Assert.Equal(2, log.Everything.Count);
        Assert.Equal(planned.Id.Value, back.Value("Reservation"));
        Assert.Contains("has somewhere to tune again", back.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a reservation that can be tuned again and has no tuner to record on is written down as contended, so the line that later gives it a tuner has one before it")]
    public async Task AReservationThatComesBackFromNowhereToTuneIntoContentionIsWrittenDownAsContended()
    {
        WrittenLines log = new();
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, TuningResolution.Refused(TuningRefusal.NoSelectedChannel));

        Reservation kept = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation stranded = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ledger.Standing(kept, stranded);
        ReservationSchedulingService narrow = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial), log);
        await narrow.RecalculateAsync(Cancel);

        Assert.Equal(ReservationState.Scheduled, stranded.State);
        Assert.Contains("has nowhere to tune", Assert.Single(log.Everything).Text, StringComparison.Ordinal);

        directory.Answer(1032, Terrestrial29);
        await narrow.RecalculateAsync(Cancel);
        await narrow.RecalculateAsync(Cancel);

        Assert.Equal(ReservationState.Conflict, stranded.State);
        Assert.Equal(3, log.Everything.Count);

        WrittenLine back = Assert.Single(log.Everything, line => line.Level is LogLevel.Information);
        WrittenLine contended = Assert.Single(log.Saying("stands contended"));

        Assert.Equal(stranded.Id.Value, back.Value("Reservation"));
        Assert.Contains("has somewhere to tune again", back.Text, StringComparison.Ordinal);
        Assert.Equal(LogLevel.Warning, contended.Level);
        Assert.Null(contended.Thrown);
        Assert.Equal(stranded.Id.Value, contended.Value("Reservation"));

        await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial, TunerKind.Terrestrial), log)
            .RecalculateAsync(Cancel);

        WrittenLine seated = Assert.Single(log.Saying("has a tuner to record on again"));

        Assert.Equal(4, log.Everything.Count);
        Assert.Equal(stranded.Id.Value, seated.Value("Reservation"));
    }

    [Fact(DisplayName = "a run that writes nothing because the tuners cannot be counted names no reservation in the log")]
    public async Task ARunThatWritesNothingNamesNoReservationInTheLog()
    {
        WrittenLines log = new();
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        SchedulingRun run = await Scheduler(ledger, directory, write, null, log)
            .CreateAsync(ReservationFixtures.Planned(), Cancel);

        Assert.Equal(SchedulingRefusal.CapacityUnknown, run.Refusal);
        Assert.Empty(log.Everything);
    }

    [Fact]
    public async Task AReservationLeftWithNowhereToTuneIsNotNamedAsDisplaced()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = TwoServices();

        Reservation revised = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()));
        Reservation stranded = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032));

        ledger.Standing(revised, stranded);
        ReservationSchedulingService scheduler =
            Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial, TunerKind.Terrestrial));
        await scheduler.RecalculateAsync(Cancel);
        directory.Answer(1032, TuningResolution.Refused(TuningRefusal.NoSelectedChannel));

        SchedulingRun run = await scheduler
            .ReviseAsync(revised, new ReservationRevision { Priority = new Priority(30) }, Cancel);

        Assert.True(stranded.ReceptionUnavailable);
        Assert.Empty(run.Displaced);
    }

    [Fact]
    public async Task AReservationThatComesBackFromNowhereToTuneIntoContentionIsNotNamedAsDisplaced()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, TuningResolution.Refused(TuningRefusal.NoSelectedChannel));

        Reservation revised = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation stranded = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ledger.Standing(revised, stranded);
        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial));
        await scheduler.RecalculateAsync(Cancel);
        directory.Answer(1032, Terrestrial29);

        SchedulingRun run = await scheduler
            .ReviseAsync(revised, new ReservationRevision { Priority = new Priority(30) }, Cancel);

        Assert.False(stranded.ReceptionUnavailable);
        Assert.Equal(ReservationState.Conflict, stranded.State);
        Assert.Empty(run.Displaced);
    }

    [Fact]
    public async Task NothingIsWrittenWhenTheTunersCannotBeCounted()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        Reservation planned = ReservationFixtures.Planned();
        SchedulingRun run = await Scheduler(ledger, directory, write, capacity: null).CreateAsync(planned, Cancel);

        Assert.False(run.Settled);
        Assert.Equal(SchedulingRefusal.CapacityUnknown, run.Refusal);
        Assert.Throws<InvalidOperationException>(() => run.Plan);
        Assert.Equal(0, write.Opened);
        Assert.Empty(ledger.Wrote);
        Assert.Empty(ledger.Held);
    }

    [Fact]
    public async Task NothingIsWrittenWhenTheSelectionCannotBeAnsweredEither()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, TuningResolution.Refused(TuningRefusal.LedgerUnreadable));

        Reservation planned = ReservationFixtures.Planned();
        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(planned, Cancel);

        Assert.False(run.Settled);
        Assert.Equal(SchedulingRefusal.CapacityUnknown, run.Refusal);
        Assert.Empty(ledger.Wrote);
        Assert.Empty(ledger.Held);
        Assert.Equal(ReservationState.Scheduled, planned.State);
        Assert.False(planned.ReceptionUnavailable);
    }

    [Fact]
    public async Task ASeatThatCannotBePlacedIsLeftOutRatherThanStoppingTheRun()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, TuningResolution.Refused(TuningRefusal.CapacityUnknown));

        Reservation reachable = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()));
        Reservation beyond = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032));
        ledger.Standing(beyond);

        SchedulingRun run = await Scheduler(ledger, directory, write, Unplaceable("adapter9"))
            .CreateAsync(reachable, Cancel);

        Assert.True(run.Settled);
        Assert.Equal(1, run.SeatsLeftOut);
        Assert.Equal(AllocationVerdict.Secured, run.Plan.For(reachable.Id).Verdict);
        Assert.Equal(AllocationVerdict.Unreachable, run.Plan.For(beyond.Id).Verdict);
        Assert.True(beyond.ReceptionUnavailable);
        Assert.Equal(ReservationState.Scheduled, reachable.State);
        Assert.Contains($"add {reachable.Id.Value}", ledger.Wrote);
    }

    [Fact]
    public async Task ARunThatPlacedEverySeatSaysItLeftNoneOut()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(ReservationFixtures.Planned(), Cancel);

        Assert.Equal(0, run.SeatsLeftOut);
    }

    [Fact]
    public async Task NowhereToTuneIsMarkedRatherThanTakenForSecured()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, TuningResolution.Refused(TuningRefusal.NoSelectedChannel));

        Reservation planned = ReservationFixtures.Planned();
        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(planned, Cancel);

        Assert.Equal(AllocationVerdict.Unreachable, run.Plan.For(planned.Id).Verdict);
        Assert.True(planned.ReceptionUnavailable);
        Assert.Equal(Now, planned.ReceptionUnavailableSince);
        Assert.Equal(ReservationState.Scheduled, planned.State);
    }

    [Fact]
    public async Task AServiceThatHasSomewhereToTuneAgainStopsBeingMarked()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, TuningResolution.Refused(TuningRefusal.NoSuchService));

        Reservation planned = ReservationFixtures.Planned();
        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial));
        await scheduler.CreateAsync(planned, Cancel);

        Assert.True(planned.ReceptionUnavailable);

        directory.Answer(1024, Terrestrial27);
        SchedulingRun again = await scheduler.RecalculateAsync(Cancel);

        Assert.Equal(AllocationVerdict.Secured, again.Plan.For(planned.Id).Verdict);
        Assert.False(planned.ReceptionUnavailable);
        Assert.Null(planned.ReceptionUnavailableSince);
    }

    [Fact]
    public async Task TheGroupingKeyIsResolvedAgainOnEveryRunRatherThanKept()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial27);

        Reservation first = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1024),
            priority: new Priority(20));
        Reservation second = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial));
        await scheduler.CreateAsync(first, Cancel);
        await scheduler.CreateAsync(second, Cancel);

        Assert.Equal(ReservationState.Scheduled, second.State);

        directory.Answer(1032, Terrestrial29);
        SchedulingRun again = await scheduler.RecalculateAsync(Cancel);

        Assert.Equal(AllocationVerdict.Secured, again.Plan.For(first.Id).Verdict);
        Assert.Equal(AllocationVerdict.Contended, again.Plan.For(second.Id).Verdict);
        Assert.Equal(ReservationState.Conflict, second.State);
    }

    [Fact]
    public async Task OneRunAsksTheSelectionOnceForEachServiceAndTheNextRunAsksAgain()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        ledger.Standing(
            ReservationFixtures.Planned(programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId())),
            ReservationFixtures.Planned(programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId())),
            ReservationFixtures.Planned(programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId())));

        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial));
        await scheduler.RecalculateAsync(Cancel);

        Assert.Equal([1024], directory.Asked);

        await scheduler.RecalculateAsync(Cancel);

        Assert.Equal([1024, 1024], directory.Asked);
    }

    [Fact]
    public async Task APreviewWeighsTheProposedAgainstWhatIsStandingWithoutTouchingIt()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        Reservation standing = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(10));
        ReservationSchedulingService scheduler = Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial));
        await scheduler.CreateAsync(standing, Cancel);

        Reservation proposed = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(20));

        ledger.Wrote.Clear();
        SchedulingRun preview = await scheduler.PreviewAsync([proposed], Cancel);

        Assert.Equal(AllocationVerdict.Secured, preview.Plan.For(proposed.Id).Verdict);
        Assert.Equal(AllocationVerdict.Contended, preview.Plan.For(standing.Id).Verdict);
        Assert.Equal(ReservationState.Scheduled, standing.State);
        Assert.Empty(ledger.Wrote);
        Assert.DoesNotContain(proposed, ledger.Held);
    }

    [Fact]
    public async Task APreviewOfNothingStillWeighsWhatIsStanding()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        Reservation standing = ReservationFixtures.Planned();
        ledger.Standing(standing);

        SchedulingRun preview = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .PreviewAsync([], Cancel);

        Assert.Equal(AllocationVerdict.Secured, preview.Plan.For(standing.Id).Verdict);
    }

    [Fact]
    public async Task APreviewSaysNothingWhenTheTunersCannotBeCounted()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        ledger.Standing(ReservationFixtures.Planned());

        SchedulingRun preview = await Scheduler(ledger, directory, write, capacity: null)
            .PreviewAsync([ReservationFixtures.Planned()], Cancel);

        Assert.False(preview.Settled);
        Assert.Equal(SchedulingRefusal.CapacityUnknown, preview.Refusal);
        Assert.Empty(directory.Asked);
    }

    [Fact]
    public async Task AReservationWhoseAfterMarginIsStillRunningKeepsItsSeat()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        ledger.Standing(ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20),
            startAt: Now.AddMinutes(-65),
            endAt: Now.AddMinutes(-5),
            marginAfter: Margin.OfSeconds(1800)));

        Reservation wanting = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10),
            startAt: Now,
            endAt: Now.AddMinutes(20));

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(wanting, Cancel);

        Assert.Equal(AllocationVerdict.Contended, run.Plan.For(wanting.Id).Verdict);
    }

    [Fact]
    public async Task AReservationFurtherOutThanTheGuideReachesIsWeighedToo()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        ledger.Standing(ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20),
            startAt: Now.AddDays(30),
            endAt: Now.AddDays(30).AddHours(1)));

        Reservation wanting = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10),
            startAt: Now.AddDays(30),
            endAt: Now.AddDays(30).AddHours(1));

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(wanting, Cancel);

        Assert.Equal(AllocationVerdict.Contended, run.Plan.For(wanting.Id).Verdict);
    }

    [Fact]
    public async Task TheDriverIsNeverAskedWhileTheLedgerIsHeldOpenForWriting()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new(write);
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);
        HeldSeating seats = new(Seats(TunerKind.Terrestrial, TunerKind.Terrestrial), write);

        ledger.Standing(ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032)));

        ReservationSchedulingService scheduler = new(
            ledger,
            new NoRecordings(),
            seats,
            directory,
            write,
            RollingHorizon.Default,
            new SilentEvents(),
            new FixedClock(Now),
            NullLogger<ReservationSchedulingService>.Instance);

        SchedulingRun run = await scheduler.CreateAsync(ReservationFixtures.Planned(), Cancel);

        Assert.True(run.Settled);
        Assert.Equal(1, write.Committed);
        Assert.NotEmpty(directory.Asked);
        Assert.True(seats.Reads > 0);
        Assert.Equal(0, directory.AskedWhileWriting);
        Assert.Equal(0, seats.ReadWhileWriting);
    }

    [Theory]
    [InlineData(ReservationMove.Keep)]
    [InlineData(ReservationMove.Cancel)]
    [InlineData(ReservationMove.Restore)]
    public async Task RevisingAsksTheDriverNothingWhileTheLedgerIsHeldOpen(ReservationMove move)
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new(write);
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);
        HeldSeating seats = new(Seats(TunerKind.Terrestrial, TunerKind.Terrestrial), write);

        Reservation beside = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032));
        Reservation revised = move is ReservationMove.Restore
            ? ReservationFixtures.Rehydrated(ReservationState.Cancelled)
            : ReservationFixtures.Planned();
        ledger.Standing(beside, revised);

        ReservationSchedulingService scheduler = new(
            ledger,
            new NoRecordings(),
            seats,
            directory,
            write,
            RollingHorizon.Default,
            new SilentEvents(),
            new FixedClock(Now),
            NullLogger<ReservationSchedulingService>.Instance);

        SchedulingRun run = await scheduler.ReviseAsync(
            revised,
            new ReservationRevision { Priority = new Priority(40), Move = move },
            Cancel);

        Assert.True(run.Settled);
        Assert.Equal(1, write.Opened);
        Assert.Equal(1, write.Committed);
        Assert.NotEmpty(directory.Asked);
        Assert.True(seats.Reads > 0);
        Assert.Equal(0, directory.AskedWhileWriting);
        Assert.Equal(0, seats.ReadWhileWriting);
        Assert.Contains($"save {revised.Id.Value}", ledger.Wrote);
        Assert.Empty(ledger.WroteOutsideAWrite);
    }

    [Fact]
    public async Task APreviewAsksNothingWhileTheLedgerIsHeldOpenEither()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new(write);
        directory.Answer(1024, Terrestrial27);
        HeldSeating seats = new(Seats(TunerKind.Terrestrial), write);
        ledger.Standing(ReservationFixtures.Planned());

        ReservationSchedulingService scheduler = new(
            ledger,
            new NoRecordings(),
            seats,
            directory,
            write,
            RollingHorizon.Default,
            new SilentEvents(),
            new FixedClock(Now),
            NullLogger<ReservationSchedulingService>.Instance);

        await scheduler.PreviewAsync([], Cancel);

        Assert.Equal(0, write.Opened);
        Assert.NotEmpty(directory.Asked);
    }

    [Fact]
    public async Task AReservationChangedByAnotherHandWhileTheRunWasWritingStopsTheRunRatherThanBeingWrittenOver()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new(write);
        directory.Answer(1024, Terrestrial27);
        Reservation standing = ReservationFixtures.Planned();
        ledger.Standing(standing);
        ledger.RefuseToSave = new ReservationMovedMeanwhileException([standing.Id]);

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(ReservationFixtures.Planned(), Cancel);

        Assert.False(run.Settled);
        Assert.Equal(SchedulingRefusal.SomethingArrivedWhileReading, run.Refusal);
    }

    [Fact]
    public async Task AServiceThatArrivedAfterTheDriverWasAskedStopsTheRunRatherThanBeingGuessedAt()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new(write);
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        ledger.ArrivesAfterTheFirstList.Add(ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032)));

        Reservation planned = ReservationFixtures.Planned();
        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(planned, Cancel);

        Assert.False(run.Settled);
        Assert.Equal(SchedulingRefusal.SomethingArrivedWhileReading, run.Refusal);
        Assert.Equal(0, directory.AskedWhileWriting);
        Assert.Empty(ledger.Wrote);
        Assert.DoesNotContain(planned, ledger.Held);
    }

    [Fact]
    public async Task AReservationThatArrivedOnAServiceAlreadyAskedAboutIsWeighedRatherThanRefused()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new(write);
        directory.Answer(1024, Terrestrial27);

        ledger.ArrivesAfterTheFirstList.Add(ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId())));

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(ReservationFixtures.Planned(), Cancel);

        Assert.True(run.Settled);
        Assert.Equal(2, run.Plan.Decisions.Count);
        Assert.Equal(0, directory.AskedWhileWriting);
    }

    [Fact]
    public async Task AWriteThatFailsHalfWayIsRolledBack()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write) { RefuseToAdd = new InvalidOperationException("the ledger said no") };
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);

        Reservation planned = ReservationFixtures.Planned();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial)).CreateAsync(planned, Cancel));

        Assert.Equal(1, write.RolledBack);
        Assert.Equal(0, write.Committed);
        Assert.Empty(ledger.Held);
    }

    [Fact]
    public async Task RecalculatingAnEmptyLedgerIsAPlanThatSaysNothing()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);

        SchedulingRun run = await Scheduler(ledger, new TuningByService(), write, Seats(TunerKind.Terrestrial))
            .RecalculateAsync(Cancel);

        Assert.True(run.Settled);
        Assert.Empty(run.Plan.Decisions);
    }

    [Fact]
    public async Task ARecordingStillRunningKeepsItsSeatAndTheNextOneWaits()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        Reservation running = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Now.AddMinutes(-10),
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            startAt: Now.AddMinutes(-10),
            endAt: Now.AddMinutes(50));
        ledger.Standing(running);

        Reservation wanting = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            startAt: Now,
            endAt: Now.AddMinutes(30),
            priority: new Priority(99));

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(wanting, Cancel);

        Assert.Equal(AllocationVerdict.Pinned, run.Plan.For(running.Id).Verdict);
        Assert.Equal(AllocationVerdict.Contended, run.Plan.For(wanting.Id).Verdict);
        Assert.Equal(ReservationState.Scheduled, running.State);
        Assert.Equal(ReservationState.Conflict, wanting.State);
    }

    [Fact]
    public async Task ARecordingThatKeepsItsSeatIsNotNamedAsDisplacedByAHigherPriority()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = TwoServices();

        Reservation running = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Now.AddMinutes(-10),
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            startAt: Now.AddMinutes(-10),
            endAt: Now.AddMinutes(50),
            priority: new Priority(1));
        ledger.Standing(running);

        Reservation wanting = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            startAt: Now,
            endAt: Now.AddMinutes(30),
            priority: new Priority(99));

        SchedulingRun run = await Scheduler(ledger, directory, write, Seats(TunerKind.Terrestrial))
            .CreateAsync(wanting, Cancel);

        Assert.Equal(ReservationState.Scheduled, running.State);
        Assert.Empty(run.Displaced);
    }

    [Fact]
    public async Task ARecordingWhoseServiceCannotBeTunedAnyMoreKeepsTheTunerItIsRunningOn()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1032, Terrestrial29);
        RunningRecordings recordings = new();

        Reservation running = RunningSince(Now.AddMinutes(-10), Now.AddMinutes(50));
        ledger.Standing(running);
        recordings.Running(running, "seat0", Now.AddMinutes(50));

        Reservation wanting = Wanting(Now, Now.AddMinutes(30));

        SchedulingRun run = await Scheduler(
                ledger,
                directory,
                write,
                Seats(TunerKind.Terrestrial, TunerKind.Satellite),
                recordings)
            .CreateAsync(wanting, Cancel);

        Assert.Equal(AllocationVerdict.Pinned, run.Plan.For(running.Id).Verdict);
        Assert.Equal(AllocationVerdict.Contended, run.Plan.For(wanting.Id).Verdict);
        Assert.Equal(ReservationState.Conflict, wanting.State);
    }

    [Fact]
    public async Task ARecordingWhoseServiceCannotBeTunedAnyMoreLeavesTheTunersItIsNotOnFree()
    {
        WatchedWrite write = new();
        HeldReservations ledger = new(write);
        TuningByService directory = new();
        directory.Answer(1032, Terrestrial29);
        RunningRecordings recordings = new();

        Reservation running = RunningSince(Now.AddMinutes(-10), Now.AddMinutes(50));
        ledger.Standing(running);
        recordings.Running(running, "seat1", Now.AddMinutes(50));

        Reservation wanting = Wanting(Now, Now.AddMinutes(30));

        SchedulingRun run = await Scheduler(
                ledger,
                directory,
                write,
                Seats(TunerKind.Terrestrial, TunerKind.Satellite),
                recordings)
            .CreateAsync(wanting, Cancel);

        Assert.Equal(AllocationVerdict.Secured, run.Plan.For(wanting.Id).Verdict);
        Assert.Equal(ReservationState.Scheduled, wanting.State);
    }

    private static Reservation RunningSince(DateTime from, DateTime to)
        => ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: from,
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            startAt: from,
            endAt: to);

    private static Reservation Wanting(DateTime from, DateTime to)
        => ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            startAt: from,
            endAt: to);

    private static TunerCapacity Unplaceable(params string[] deviceIds)
        => new(
            [new TunerSeat("seat0", BroadcastReception.Of(TunerKind.Terrestrial), Faulted: false)],
            deviceIds);

    private static TuningByService TwoServices()
    {
        TuningByService directory = new();
        directory.Answer(1024, Terrestrial27);
        directory.Answer(1032, Terrestrial29);

        return directory;
    }

    private static ReservationSchedulingService OneSeat(HeldReservations ledger, WatchedWrite write)
        => Scheduler(ledger, TwoServices(), write, Seats(TunerKind.Terrestrial));

    private static async Task<(Reservation Kept, Reservation Lost)> TwoAfterOneSeatAsync(
        HeldReservations ledger,
        WatchedWrite write)
    {
        Reservation kept = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId()),
            priority: new Priority(20));
        Reservation lost = ReservationFixtures.Planned(
            programme: ReservationFixtures.Programme(ReservationFixtures.NextEventId(), serviceId: 1032),
            priority: new Priority(10));

        ReservationSchedulingService scheduler = OneSeat(ledger, write);
        await scheduler.CreateAsync(kept, Cancel);
        await scheduler.CreateAsync(lost, Cancel);

        return (kept, lost);
    }

    private static TunerCapacity Seats(params TunerKind[] kinds)
        => new(
            [
                .. kinds.Select((kind, index) =>
                    new TunerSeat($"seat{index}", BroadcastReception.Of(kind), Faulted: false)),
            ],
            []);

    private static ReservationSchedulingService Scheduler(
        HeldReservations ledger,
        TuningByService directory,
        WatchedWrite write,
        TunerCapacity? capacity)
        => Scheduler(ledger, directory, write, capacity, new SilentEvents());

    private static ReservationSchedulingService Scheduler(
        HeldReservations ledger,
        TuningByService directory,
        WatchedWrite write,
        TunerCapacity? capacity,
        SilentEvents events)
        => Scheduler(ledger, directory, write, capacity, new NoRecordings(), events);

    private static ReservationSchedulingService Scheduler(
        HeldReservations ledger,
        TuningByService directory,
        WatchedWrite write,
        TunerCapacity? capacity,
        IRecordingRepository recordings,
        SilentEvents? events = null,
        WrittenLines? log = null)
        => new(
            ledger,
            recordings,
            new HeldSeating(capacity),
            directory,
            write,
            RollingHorizon.Default,
            events ?? new SilentEvents(),
            new FixedClock(Now),
            log?.For<ReservationSchedulingService>() ?? NullLogger<ReservationSchedulingService>.Instance);

    private static ReservationSchedulingService Scheduler(
        HeldReservations ledger,
        TuningByService directory,
        WatchedWrite write,
        TunerCapacity? capacity,
        WrittenLines log)
        => Scheduler(ledger, directory, write, capacity, new NoRecordings(), null, log);
}

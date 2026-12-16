using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Reservations;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Reservations;

using Puppis.Contracts;

using SilentEvents = Carina.TestSupport.SilentEvents;

namespace Carina.Infrastructure.Tests.Unit.Infra.Reservations;

[Trait("Category", "Unit")]
public sealed class ReservationOutcomeServiceTests
{
    private static readonly DateTime Opens = ReservationFixtures.Now.AddHours(2);

    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(5);

    private static readonly DateTime AfterItAll = Opens.AddHours(3);

    public static TheoryData<ReservationOutcomeKind> WhatSettlesAReservation =>
        [.. ReservationOutcomeKinds.Settling.Where(kind => kind is not ReservationOutcomeKind.Competing)];

    public static TheoryData<ReservationOutcomeKind> WhatIsOnlyNotedOnTheWay =>
        [.. ReservationOutcomeKinds.AlongTheWay];

    [Fact]
    public async Task AReservationNothingEverClaimedStopsSayingItsTunerIsSecured()
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, waiting);

        ReservationOutcomeRun run = await Run(held);

        Assert.Equal([new ReservationOutcomeRecord(waiting.Id, ReservationOutcomeKind.Missed)], run.Recorded);
        Assert.Equal(ReservationState.Missed, waiting.State);

        ReservationOutcome recorded = Assert.Single(held.Outcomes.Held);

        Assert.Equal(ReservationOutcomeKind.Missed, recorded.Kind);
        Assert.Equal(waiting.Id, recorded.ReservationId);
        Assert.Equal(waiting.SnapshotName, recorded.SnapshotName);
        Assert.Equal(waiting.EffectiveStartAt, recorded.EffectiveStartAt);
        Assert.Equal(waiting.EffectiveEndAt, recorded.EffectiveEndAt);
        Assert.Equal(AfterItAll, recorded.OccurredAt);
        Assert.Empty(recorded.RecordedInstead);
        Assert.Null(recorded.TuneFailure);
        Assert.Null(recorded.RecordingOutcome);
    }

    [Fact]
    public async Task AReservationThatLostTheContestNamesWhatWasRecordedInstead()
    {
        Reservation lost = ReservationFixtures.Rehydrated(ReservationState.Conflict, startAt: Opens);
        Reservation won = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Complete,
            startAt: Opens.AddMinutes(30));
        Reservation elsewhere = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens.AddHours(2),
            outcome: RecordingOutcome.Complete,
            startAt: Opens.AddHours(2));
        Held held = Standing(AfterItAll, lost, won, elsewhere);

        ReservationOutcomeRun run = await Run(held);

        Assert.Equal([new ReservationOutcomeRecord(lost.Id, ReservationOutcomeKind.Competing)], run.Recorded);
        Assert.Equal(ReservationState.Missed, lost.State);

        ReservationOutcome recorded = Assert.Single(held.Outcomes.Held);

        Assert.Equal(ReservationOutcomeKind.Competing, recorded.Kind);
        Assert.Equal([won.Id.Value], recorded.RecordedInstead);
    }

    [Fact]
    public async Task WhatWasRecordedInsteadIsNamedOldestFirst()
    {
        Reservation lost = ReservationFixtures.Rehydrated(ReservationState.Conflict, startAt: Opens);
        Reservation earlier = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens.AddMinutes(-10),
            outcome: RecordingOutcome.Complete,
            startAt: Opens.AddMinutes(-10));
        Reservation later = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens.AddMinutes(40),
            outcome: RecordingOutcome.Complete,
            startAt: Opens.AddMinutes(40));
        Held held = Standing(AfterItAll, lost, later, earlier);

        await Run(held);

        Assert.Equal(
            [earlier.Id.Value, later.Id.Value],
            Assert.Single(held.Outcomes.Held).RecordedInstead);
    }

    [Fact]
    public async Task WhatWasRecordedInsteadIsNamedByWhenItTookItsTunerNotByWhenItsProgrammeBegan()
    {
        Reservation lost = ReservationFixtures.Rehydrated(ReservationState.Conflict, startAt: Opens);
        Reservation begins = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens.AddMinutes(10),
            outcome: RecordingOutcome.Complete,
            startAt: Opens.AddMinutes(10));
        Reservation tunes = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens.AddMinutes(-10),
            outcome: RecordingOutcome.Complete,
            startAt: Opens.AddMinutes(20),
            marginBefore: Margin.OfSeconds(1800));
        Held held = Standing(AfterItAll, lost, begins, tunes);

        Assert.True(begins.StartAt < tunes.StartAt);
        Assert.True(tunes.EffectiveStartAt < begins.EffectiveStartAt);

        await Run(held);

        Assert.Equal(
            [tunes.Id.Value, begins.Id.Value],
            Assert.Single(held.Outcomes.Held).RecordedInstead);
    }

    [Fact]
    public async Task AReservationThatLostAContestIsNeverOneThatWasRecording()
    {
        Reservation claimed = ReservationFixtures.Rehydrated(
            ReservationState.Conflict,
            startedAt: Opens,
            startAt: Opens);
        Held held = Standing(AfterItAll, claimed);
        held.Reservations.RecordedAgainst.Add(claimed.Id);

        Assert.Empty((await Run(held)).Recorded);
        Assert.Equal(ReservationState.Conflict, claimed.State);
        Assert.Empty(held.Claims.Released);
    }

    [Fact]
    public async Task AClaimNoRecordingCameOfIsLetGoOfAsTheOutcomeIsWrittenDown()
    {
        Reservation stranded = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            startAt: Opens);
        Held held = Standing(AfterItAll, stranded);

        Assert.Equal(
            [new ReservationOutcomeRecord(stranded.Id, ReservationOutcomeKind.Missed)],
            (await Run(held)).Recorded);
        Assert.Equal([stranded.Id], held.Claims.Released);
        Assert.False(stranded.IsPinned);
        Assert.Equal(ReservationState.Missed, stranded.State);
    }

    [Fact]
    public async Task AClaimThatCannotBeLetGoOfIsLeftForTheRecordingThatTookIt()
    {
        Reservation landed = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            startAt: Opens);
        Held held = Standing(AfterItAll, landed);
        held.Claims.Kept.Add(landed.Id);

        Assert.Empty((await Run(held)).Recorded);
        Assert.Empty(held.Outcomes.Held);
        Assert.True(landed.IsPinned);
        Assert.Equal(ReservationState.Scheduled, landed.State);
    }

    [Fact]
    public async Task AReservationThatNeverHeldAClaimHasNothingToLetGoOf()
    {
        Reservation gone = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, gone);

        Assert.Single((await Run(held)).Recorded);
        Assert.Empty(held.Claims.Released);
        Assert.Equal(ReservationState.Missed, gone.State);
    }

    [Fact]
    public async Task ARecordingThatFailedIsRecordedWithoutMovingTheReservation()
    {
        Reservation failed = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Failed,
            startAt: Opens);
        Held held = Standing(AfterItAll, failed);

        ReservationOutcomeRun run = await Run(held);

        Assert.Equal(
            [new ReservationOutcomeRecord(failed.Id, ReservationOutcomeKind.RecordingFailure)],
            run.Recorded);
        Assert.Equal(ReservationState.Scheduled, failed.State);

        ReservationOutcome recorded = Assert.Single(held.Outcomes.Held);

        Assert.Equal(ReservationOutcomeKind.RecordingFailure, recorded.Kind);
        Assert.Equal(RecordingOutcome.Failed, recorded.RecordingOutcome);
        Assert.Empty(recorded.RecordedInstead);
    }

    [Fact]
    public async Task ARecordingCutShortIsWrittenDownTooBecauseSomethingWasPromisedAndNotDelivered()
    {
        Reservation cut = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Truncated,
            startAt: Opens);
        Held held = Standing(AfterItAll, cut);

        ReservationOutcomeRun run = await Run(held);

        Assert.Equal(
            [new ReservationOutcomeRecord(cut.Id, ReservationOutcomeKind.RecordingFailure)],
            run.Recorded);
        Assert.Equal(RecordingOutcome.Truncated, Assert.Single(held.Outcomes.Held).RecordingOutcome);
    }

    [Fact]
    public async Task AFailureReachesTheLedgerWithEveryClassTheRecordingWroteAndNoneTwice()
    {
        Reservation failed = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Failed,
            startAt: Opens);
        Held held = Standing(AfterItAll, failed);
        held.Recordings.Rows.Add(Settled(
            failed,
            RecordingFault.NothingLanded,
            RecordingFault.ShortOfTheWindow,
            RecordingFault.NothingLanded));

        await Run(held);

        Assert.Equal(
            [RecordingFault.NothingLanded, RecordingFault.ShortOfTheWindow],
            Assert.Single(held.Outcomes.Held).Faults);
    }

    [Fact]
    public async Task ARecordingThatEndedWellIsNotRecordedAtAll()
    {
        Reservation complete = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Complete,
            startAt: Opens);
        Held held = Standing(AfterItAll, complete);

        ReservationOutcomeRun run = await Run(held);

        Assert.Empty(run.Recorded);
        Assert.Empty(held.Outcomes.Held);
    }

    [Fact]
    public async Task ARecordingThatCameOutWholeButScrambledIsWrittenDownAsAFailureOfTheRecording()
    {
        Reservation complete = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Complete,
            startAt: Opens);
        Held held = Standing(AfterItAll, complete);
        held.Recordings.Rows.Add(Whole(complete, RecordingFault.ScramblingUnresolved));
        held.Reservations.LeftScrambledAgainst.Add(complete.Id);

        ReservationOutcomeRun run = await Run(held);

        Assert.Equal(
            [new ReservationOutcomeRecord(complete.Id, ReservationOutcomeKind.RecordingFailure)],
            run.Recorded);
        Assert.Equal(ReservationState.Scheduled, complete.State);

        ReservationOutcome recorded = Assert.Single(held.Outcomes.Held);

        Assert.Equal(RecordingOutcome.Complete, recorded.RecordingOutcome);
        Assert.Equal([RecordingFault.ScramblingUnresolved], recorded.Faults);
        Assert.True(recorded.LeftScrambled);
    }

    [Fact]
    public async Task ARecordingLeftScrambledIsWrittenDownOnce()
    {
        Reservation complete = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Complete,
            startAt: Opens);
        Held held = Standing(AfterItAll, complete);
        held.Recordings.Rows.Add(Whole(complete, RecordingFault.ScramblingUnresolved));
        held.Reservations.LeftScrambledAgainst.Add(complete.Id);

        await Run(held);
        ReservationOutcomeRun again = await Run(held);

        Assert.Empty(again.Recorded);
        Assert.Single(held.Outcomes.Held);
    }

    [Fact]
    public async Task AReservationIsLeftAloneUntilItsWindowHasClosedAndIsRecordedOnceItHas()
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held early = Standing(waiting.EffectiveEndAt.AddSeconds(-1), waiting);

        Assert.Empty((await Run(early)).Recorded);
        Assert.Empty(early.Outcomes.Held);
        Assert.Equal(ReservationState.Scheduled, waiting.State);

        Held late = Standing(waiting.EffectiveEndAt, waiting);
        ReservationOutcomeRun run = await Run(late);

        Assert.Equal([new ReservationOutcomeRecord(waiting.Id, ReservationOutcomeKind.Missed)], run.Recorded);
        Assert.Equal(ReservationState.Missed, waiting.State);
    }

    [Fact]
    public async Task AReservationWhoseGraceHasNotRunOutIsLeftAloneEvenThoughItsWindowHasClosed()
    {
        Reservation brief = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startAt: Opens,
            endAt: Opens.AddMinutes(2));
        Held early = Standing(brief.EffectiveStartAt + Grace - TimeSpan.FromSeconds(1), brief);

        Assert.Empty((await Run(early)).Recorded);
        Assert.Equal(ReservationState.Scheduled, brief.State);

        Held late = Standing(brief.EffectiveStartAt + Grace, brief);

        Assert.Equal(
            [new ReservationOutcomeRecord(brief.Id, ReservationOutcomeKind.Missed)],
            (await Run(late)).Recorded);
    }

    [Fact]
    public async Task WhatIsAlreadyInTheLedgerIsNotRecordedAgain()
    {
        Reservation failed = ReservationFixtures.Rehydrated(
            ReservationState.Scheduled,
            startedAt: Opens,
            outcome: RecordingOutcome.Failed,
            startAt: Opens);
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, failed, waiting);

        Assert.Equal(2, (await Run(held)).Recorded.Count);
        Assert.Empty((await Run(held)).Recorded);
        Assert.Equal(2, held.Outcomes.Held.Count);
    }

    [Fact]
    public async Task EverythingARunWritesIsWrittenInsideOneWrite()
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, waiting);

        await Run(held);

        Assert.Equal(1, held.Write.Opened);
        Assert.Equal(1, held.Write.Committed);
        Assert.Empty(held.Outcomes.WroteOutsideAWrite);
        Assert.Empty(held.Reservations.WroteOutsideAWrite);
    }

    [Fact]
    public async Task ARunWithNothingToSayOpensNoWrite()
    {
        Held held = Standing(AfterItAll);

        Assert.Empty((await Run(held)).Recorded);
        Assert.Equal(0, held.Write.Opened);
    }

    [Fact]
    public async Task ARunThatWroteDownWhatBecameOfAReservationTellsTheScreens()
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, waiting);

        await Run(held);

        Assert.Equal([AppEventName.Reservations], held.Events.Signalled);
    }

    [Fact]
    public async Task ARunWithNothingToSayTellsTheScreensNothing()
    {
        Held held = Standing(AfterItAll);

        await Run(held);
        await Run(held);

        Assert.Empty(held.Events.Signalled);
    }

    [Theory]
    [MemberData(nameof(WhatIsOnlyNotedOnTheWay))]
    public async Task AReservationCarryingALineThatSettledNothingIsStillJudgedWhenItsWindowCloses(
        ReservationOutcomeKind noted)
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, waiting);
        held.Outcomes.Standing(Noted(waiting, noted));

        ReservationOutcomeRun run = await Run(held);

        Assert.Equal([new ReservationOutcomeRecord(waiting.Id, ReservationOutcomeKind.Missed)], run.Recorded);
        Assert.Equal(ReservationState.Missed, waiting.State);
        Assert.Contains(held.Outcomes.Held, outcome => outcome.Kind == ReservationOutcomeKind.Missed);
    }

    [Theory]
    [MemberData(nameof(WhatSettlesAReservation))]
    public async Task AReservationAlreadySettledByALineIsLeftAlone(ReservationOutcomeKind settled)
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, waiting);
        held.Outcomes.Standing(Noted(waiting, settled));

        Assert.Empty((await Run(held)).Recorded);
        Assert.Equal(ReservationState.Scheduled, waiting.State);
        Assert.Equal([settled], [.. held.Outcomes.Held.Select(outcome => outcome.Kind)]);
    }

    [Fact]
    public async Task Fr2AReservationNoTunerWasFreeForAtItsStartIsSettledAsLostWithoutASecondLine()
    {
        Reservation waiting = ReservationFixtures.Rehydrated(ReservationState.Scheduled, startAt: Opens);
        Held held = Standing(AfterItAll, waiting);
        held.Outcomes.Standing(Noted(waiting, ReservationOutcomeKind.Competing));

        Assert.Equal(
            [new ReservationOutcomeRecord(waiting.Id, ReservationOutcomeKind.Competing)],
            (await Run(held)).Recorded);
        Assert.Equal(ReservationState.Missed, waiting.State);
        Assert.Equal(ReservationEndingKind.Competing, waiting.EndedWithout?.Kind);
        Assert.Equal(waiting.EffectiveStartAt, waiting.EndedWithout?.At);
        Assert.Equal([ReservationOutcomeKind.Competing], [.. held.Outcomes.Held.Select(outcome => outcome.Kind)]);
        Assert.Empty((await Run(held)).Recorded);
    }

    private static ReservationOutcome Noted(Reservation reservation, ReservationOutcomeKind kind)
        => kind switch
        {
            ReservationOutcomeKind.Retried => ReservationOutcome.RecordRetry(
                ReservationOutcomeId.New(),
                reservation,
                RetryAttempt.Unanswered,
                reservation.EffectiveStartAt),
            ReservationOutcomeKind.GaveUpRetrying => ReservationOutcome.RecordGivingUp(
                ReservationOutcomeId.New(),
                reservation,
                RetryGiveUp.AttemptsSpent,
                null,
                reservation.EffectiveStartAt),
            _ => ReservationOutcome.Record(
                ReservationOutcomeId.New(),
                reservation,
                kind,
                kind is ReservationOutcomeKind.TuneFailure ? TuneFailureKind.NoLock : null,
                kind is ReservationOutcomeKind.RecordingFailure ? RecordingOutcome.Failed : null,
                kind is ReservationOutcomeKind.TuneFailure ? [RecordingFault.TuneFailed] : [],
                [],
                reservation.EffectiveStartAt),
        };

    private static Recording Settled(Reservation reservation, params RecordingFault[] faults)
    {
        Recording recording = RecordingTickFixture.InFlight(
            reservation.EffectiveStartAt,
            reservation.EffectiveEndAt,
            reservationId: reservation.Id);

        foreach (RecordingFault fault in faults)
        {
            recording.Note(new OutcomeDetail(fault, null, "as it was found", reservation.EffectiveEndAt));
        }

        recording.Settle(RecordingOutcome.Failed, 0, reservation.EffectiveEndAt);

        return recording;
    }

    private static Recording Whole(Reservation reservation, params RecordingFault[] faults)
    {
        Recording recording = RecordingTickFixture.InFlight(
            reservation.EffectiveStartAt,
            reservation.EffectiveEndAt,
            reservationId: reservation.Id);

        foreach (RecordingFault fault in faults)
        {
            recording.Note(new OutcomeDetail(fault, null, "as it was found", reservation.EffectiveEndAt));
        }

        recording.Abort(reservation.EffectiveEndAt);
        recording.Settle(RecordingOutcome.Complete, 1_200_000, reservation.EffectiveEndAt);

        return recording;
    }

    private static Task<ReservationOutcomeRun> Run(Held held)
        => held.Service.RecordAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

    private static Held Standing(DateTime at, params Reservation[] reservations)
    {
        var write = new WatchedWrite();
        var outcomes = new HeldOutcomes(write);
        var ledger = new HeldReservations(write, outcomes);
        var claims = new HeldClaims();
        var recordings = new HeldRecordings();
        var events = new SilentEvents();
        ledger.Standing(reservations);

        return new Held(
            new ReservationOutcomeService(
                ledger,
                outcomes,
                claims,
                new ReservationOutcomeDomainService(outcomes, recordings),
                write,
                new ReservationOutcomeSettings { Grace = Grace },
                events,
                new FixedClock(at)),
            ledger,
            outcomes,
            claims,
            recordings,
            write,
            events);
    }

    private sealed record Held(
        ReservationOutcomeService Service,
        HeldReservations Reservations,
        HeldOutcomes Outcomes,
        HeldClaims Claims,
        HeldRecordings Recordings,
        WatchedWrite Write,
        SilentEvents Events);
}

using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.Domain.Tests.Unit.Reservations;

[Trait("Category", "Unit")]
public sealed class ReservationEndingTests
{
    private static readonly DateTime Now = ReservationFactory.Now;

    [Fact]
    public void Fr2AnEndingAtTheTunerSaysWhichOfTheFourFailuresItWas()
    {
        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(ReservationEndingKind.TuneFailure, null, null, null, null, Now));

        ReservationEnding ending = new(ReservationEndingKind.TuneFailure, TuneFailureKind.NoLock, null, null, null, Now);

        Assert.Equal(TuneFailureKind.NoLock, ending.TuneFailure);
    }

    [Fact]
    public void Fr2OnlyAReservationThatLostAContestNamesWhatWasRecordedInstead()
    {
        Guid won = Guid.NewGuid();

        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(ReservationEndingKind.Missed, null, null, won, "A programme", Now));

        ReservationEnding ending = new(ReservationEndingKind.Competing, null, null, won, "A programme", Now);

        Assert.Equal(won, ending.RecordedInstead);
        Assert.Equal("A programme", ending.RecordedInsteadTitle);
    }

    [Fact]
    public void WhatWasRecordedInsteadIsNamedByItsReservationAndItsTitleTogether()
    {
        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(ReservationEndingKind.Competing, null, null, Guid.NewGuid(), null, Now));
        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(ReservationEndingKind.Competing, null, null, null, "A programme", Now));
        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(ReservationEndingKind.Competing, null, null, Guid.Empty, "A programme", Now));
    }

    [Theory]
    [InlineData(RetryGiveUp.NotTransient, ReservationEndingKind.RecordingFailure)]
    [InlineData(RetryGiveUp.AttemptsSpent, ReservationEndingKind.TuneFailure)]
    [InlineData(RetryGiveUp.BroadcastOver, ReservationEndingKind.Missed)]
    [InlineData(RetryGiveUp.PrecheckFailed, ReservationEndingKind.Competing)]
    public void GivingUpEndsAtTheTunerOnlyForAFailureThatWouldNotPassAndAsAFailureToRecordOtherwise(
        RetryGiveUp because,
        ReservationEndingKind wrong)
    {
        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(wrong, TuneFailureKind.NoLock, because, null, null, Now));
    }

    [Fact]
    public void AnEndingIsAnInstantInUtc()
    {
        Assert.Throws<ArgumentException>(
            () => new ReservationEnding(
                ReservationEndingKind.Missed,
                null,
                null,
                null,
                null,
                DateTime.SpecifyKind(Now, DateTimeKind.Local)));
    }

    [Fact]
    public void Fr2WhatLostTheContestEndsNamingTheFirstThatWasRecordedInstead()
    {
        Reservation lost = ReservationFactory.Planned();
        Reservation won = ReservationFactory.Planned(programme: ReservationFactory.Programme(4002));

        ReservationEnding ending = ReservationEnding.Of(lost, ReservationOutcomeKind.Competing, [], won, Now)!;

        Assert.Equal(ReservationEndingKind.Competing, ending.Kind);
        Assert.Equal(won.Id.Value, ending.RecordedInstead);
        Assert.Equal(won.SnapshotName, ending.RecordedInsteadTitle);
        Assert.Equal(Now, ending.At);
    }

    [Fact]
    public void Fr2WhatLostTheContestToNothingStillRecordedEndsNamingNothing()
    {
        ReservationEnding ending =
            ReservationEnding.Of(ReservationFactory.Planned(), ReservationOutcomeKind.Competing, [], null, Now)!;

        Assert.Equal(ReservationEndingKind.Competing, ending.Kind);
        Assert.Null(ending.RecordedInstead);
        Assert.Null(ending.RecordedInsteadTitle);
    }

    [Fact]
    public void Fr2AReservationNothingWasTriedForEndsAsMissed()
    {
        ReservationEnding ending =
            ReservationEnding.Of(ReservationFactory.Planned(), ReservationOutcomeKind.Missed, [], null, Now)!;

        Assert.Equal(ReservationEndingKind.Missed, ending.Kind);
        Assert.Null(ending.TuneFailure);
        Assert.Null(ending.GaveUpBecause);
    }

    [Fact]
    public void Fr2AReservationWhoseStartsTheTunerRefusedEndsAtTheTunerWithTheLastFailure()
    {
        Reservation reservation = ReservationFactory.Planned();
        ReservationOutcome first = TuneFailed(reservation, TuneFailureKind.NoLock, Now.AddMinutes(-30));
        ReservationOutcome again = Retried(reservation, TuneFailureKind.NoData, Now.AddMinutes(-20));

        ReservationEnding ending =
            ReservationEnding.Of(reservation, ReservationOutcomeKind.Missed, [again, first], null, Now)!;

        Assert.Equal(ReservationEndingKind.TuneFailure, ending.Kind);
        Assert.Equal(TuneFailureKind.NoData, ending.TuneFailure);
        Assert.Null(ending.GaveUpBecause);
    }

    [Fact]
    public void Fr2GivingUpOnAFailureThatWouldNotPassEndsAtTheTunerSayingSo()
    {
        Reservation reservation = ReservationFactory.Planned();
        ReservationOutcome failed = TuneFailed(reservation, TuneFailureKind.StreamMismatch, Now.AddMinutes(-30));
        ReservationOutcome gaveUp = ReservationOutcome.RecordGivingUp(
            ReservationOutcomeId.New(),
            reservation,
            RetryGiveUp.NotTransient,
            TuneFailureKind.StreamMismatch,
            Now.AddMinutes(-29));

        ReservationEnding ending =
            ReservationEnding.Of(reservation, ReservationOutcomeKind.Missed, [failed, gaveUp], null, Now)!;

        Assert.Equal(ReservationEndingKind.TuneFailure, ending.Kind);
        Assert.Equal(TuneFailureKind.StreamMismatch, ending.TuneFailure);
        Assert.Equal(RetryGiveUp.NotTransient, ending.GaveUpBecause);
    }

    [Fact]
    public void Fr2GivingUpForAnyOtherReasonEndsAsAFailureToRecordSayingWhy()
    {
        Reservation reservation = ReservationFactory.Planned();
        ReservationOutcome failed = TuneFailed(reservation, TuneFailureKind.NoLock, Now.AddMinutes(-30));
        ReservationOutcome gaveUp = ReservationOutcome.RecordGivingUp(
            ReservationOutcomeId.New(),
            reservation,
            RetryGiveUp.AttemptsSpent,
            null,
            Now.AddMinutes(-10));

        ReservationEnding ending =
            ReservationEnding.Of(reservation, ReservationOutcomeKind.Missed, [failed, gaveUp], null, Now)!;

        Assert.Equal(ReservationEndingKind.RecordingFailure, ending.Kind);
        Assert.Equal(RetryGiveUp.AttemptsSpent, ending.GaveUpBecause);
        Assert.Equal(TuneFailureKind.NoLock, ending.TuneFailure);
    }

    [Fact]
    public void Fr2ARecordingThatCameToNothingEndsAsAFailureToRecord()
    {
        Reservation failed = ReservationFactory.Rehydrated(ReservationState.Scheduled, Now, RecordingOutcome.Failed);

        ReservationEnding ending =
            ReservationEnding.Of(failed, ReservationOutcomeKind.RecordingFailure, [], null, Now)!;

        Assert.Equal(ReservationEndingKind.RecordingFailure, ending.Kind);
        Assert.Null(ending.GaveUpBecause);
    }

    [Theory]
    [InlineData(RecordingOutcome.Truncated)]
    [InlineData(RecordingOutcome.Complete)]
    public void Fr2ARecordingThatLeftSomethingToWatchIsNotAnEndingWithoutOne(RecordingOutcome outcome)
    {
        Reservation recorded = ReservationFactory.Rehydrated(ReservationState.Scheduled, Now, outcome);

        Assert.Null(ReservationEnding.Of(recorded, ReservationOutcomeKind.RecordingFailure, [], null, Now));
    }

    [Theory]
    [InlineData(ReservationOutcomeKind.TuneFailure)]
    [InlineData(ReservationOutcomeKind.ProgrammeMoved)]
    [InlineData(ReservationOutcomeKind.Retried)]
    [InlineData(ReservationOutcomeKind.GaveUpRetrying)]
    public void ALineWrittenAlongTheWayEndsNothing(ReservationOutcomeKind kind)
    {
        Assert.Null(ReservationEnding.Of(ReservationFactory.Planned(), kind, [], null, Now));
    }

    private static ReservationOutcome TuneFailed(Reservation reservation, TuneFailureKind kind, DateTime at)
        => ReservationOutcome.Record(
            ReservationOutcomeId.New(),
            reservation,
            ReservationOutcomeKind.TuneFailure,
            kind,
            null,
            [RecordingFault.TuneFailed],
            [],
            at);

    private static ReservationOutcome Retried(Reservation reservation, TuneFailureKind kind, DateTime at)
        => ReservationOutcome.RecordRetry(
            ReservationOutcomeId.New(),
            reservation,
            RetryAttempt.RefusedAgain(RecordingStartFailure.TheTunerWouldNotTune(kind)),
            at);
}

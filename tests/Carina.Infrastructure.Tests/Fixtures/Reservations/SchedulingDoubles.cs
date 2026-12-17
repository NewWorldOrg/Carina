using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;

namespace Carina.Infrastructure.Tests.Fixtures.Reservations;

internal sealed class HeldClaims : IReservationRecordingContract
{
    public List<ReservationId> Released { get; } = [];

    public HashSet<ReservationId> Kept { get; } = [];

    public Task<IReadOnlyList<RecordingTick>> DueAtAsync(
        DateTime at,
        TimeSpan ahead,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<RecordingTick>>([]);

    public Task<bool> ClaimAsync(ReservationId id, DateTime at, CancellationToken cancellationToken)
        => Task.FromResult(false);

    public Task<bool> ReleaseAsync(ReservationId id, DateTime claimedAt, CancellationToken cancellationToken)
    {
        if (Kept.Contains(id))
        {
            return Task.FromResult(false);
        }

        Released.Add(id);

        return Task.FromResult(true);
    }
}

internal sealed class RunningRecordings : IRecordingRepository
{
    private readonly List<Recording> running = [];

    public void Running(Reservation reservation, string tuner, DateTime until)
    {
        RecordingId id = RecordingId.New();

        running.Add(Recording.Begin(
            id,
            reservation.Id,
            reservation.Programme,
            new OutputRoot("bulk"),
            RecordingFileName.For(id, ".m2ts"),
            reservation.EffectiveStartAt,
            until,
            ReservationFixtures.Snapshot(),
            null,
            BroadcastGroupRole.Standalone,
            reservation.EffectiveStartAt,
            new TunerDeviceId(tuner)));
    }

    public Task<Recording?> FindAsync(RecordingId id, CancellationToken cancellationToken)
        => Task.FromResult(running.FirstOrDefault(recording => recording.Id.Equals(id)));

    public Task<IReadOnlyList<Recording>> ListInFlightAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Recording>>([.. running]);

    public Task<IReadOnlyList<Recording>> ListForReservationAsync(
        ReservationId reservationId,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Recording>>(
            [.. running.Where(recording => reservationId.Equals(recording.ReservationId))]);

    public Task AddAsync(Recording recording, CancellationToken cancellationToken)
        => throw new NotSupportedException("A scheduling run does not start recordings.");

    public Task SaveAsync(Recording recording, CancellationToken cancellationToken)
        => throw new NotSupportedException("A scheduling run does not write recordings.");
}

internal sealed class FixedClock(DateTime now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
}

internal sealed class SteppingClock(DateTime now, TimeSpan eachLook) : TimeProvider
{
    private long looks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);

    public override long GetTimestamp() => Interlocked.Increment(ref looks) * eachLook.Ticks;
}

internal sealed class HeldSeating(TunerCapacity? capacity, WatchedWrite? write = null) : ITunerCapacityDirectory
{
    public int Reads { get; private set; }

    public int ReadWhileWriting { get; private set; }

    public Task<TunerCapacity?> ReadAsync(CancellationToken cancellationToken)
    {
        Reads++;

        if (write is { Open: true })
        {
            ReadWhileWriting++;
        }

        return Task.FromResult(capacity);
    }
}

internal sealed class TuningByService(WatchedWrite? write = null) : IServiceTuningDirectory
{
    private readonly Dictionary<int, TuningResolution> answers = [];

    public List<int> Asked { get; } = [];

    public int AskedWhileWriting { get; private set; }

    public TuningResolution Otherwise { get; set; } =
        TuningResolution.Refused(TuningRefusal.NoSelectedChannel);

    public void Answer(int serviceId, TuningResolution resolution) => answers[serviceId] = resolution;

    public void Answer(int serviceId, TuningParameters tuning)
        => Answer(serviceId, TuningResolution.Tunable(new CandidateChannelId(Guid.NewGuid()), tuning, impaired: false));

    public Task<TuningResolution> ResolveTuningAsync(
        NetworkId networkId,
        ServiceId serviceId,
        CancellationToken cancellationToken)
    {
        Asked.Add(serviceId.Value);

        if (write is { Open: true })
        {
            AskedWhileWriting++;
        }

        return Task.FromResult(answers.TryGetValue(serviceId.Value, out TuningResolution? held) ? held : Otherwise);
    }

    public Task<bool> CanTuneAsync(NetworkId networkId, ServiceId serviceId, CancellationToken cancellationToken)
        => Task.FromResult(
            (answers.TryGetValue(serviceId.Value, out TuningResolution? held) ? held : Otherwise).CanTune);
}

internal sealed class WatchedWrite : IAtomicWrite
{
    public int Opened { get; private set; }

    public int Committed { get; private set; }

    public int RolledBack { get; private set; }

    public bool Open { get; private set; }

    public async Task<T> AllOrNothingAsync<T>(
        Func<CancellationToken, Task<T>> write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);

        Opened++;
        Open = true;

        try
        {
            T written = await write(cancellationToken);
            Committed++;

            return written;
        }
        catch
        {
            RolledBack++;

            throw;
        }
        finally
        {
            Open = false;
        }
    }
}

internal sealed class HeldReservations(IAtomicWrite? write = null, HeldOutcomes? outcomes = null)
    : IReservationRepository
{
    private readonly List<Reservation> held = [];

    public IReadOnlyList<Reservation> Held => held;

    public List<string> Wrote { get; } = [];

    public List<string> WroteOutsideAWrite { get; } = [];

    public Exception? RefuseToAdd { get; set; }

    public Exception? RefuseToSave { get; set; }

    public List<Reservation> ArrivesAfterTheFirstList { get; } = [];

    public int Lists { get; private set; }

    public Task<PaginatedList<Reservation>> ListAsync(
        ReservationQuery query,
        CancellationToken cancellationToken)
        => Task.FromResult(new PaginatedList<Reservation>([.. held], held.Count, query.Page, query.PerPage));

    public Task<ReservationHealth> HealthAsync(DateTime at, CancellationToken cancellationToken)
        => Task.FromResult(ReservationHealth.Clear(at));

    public Task<Reservation?> FindAsync(ReservationId id, CancellationToken cancellationToken)
        => Task.FromResult(held.FirstOrDefault(reservation => reservation.Id.Equals(id)));

    public Task<Reservation?> FindByProgrammeAsync(ProgrammeRef programme, CancellationToken cancellationToken)
        => Task.FromResult(
            held.FirstOrDefault(reservation => reservation.Programme.Equals(programme))
            ?? held.FirstOrDefault(reservation => reservation.Programme.Id.Equals(programme.Id)
                                                  && reservation.StartedAt is null
                                                  && reservation.RecordingOutcome is null
                                                  && reservation.State
                                                      is ReservationState.Scheduled or ReservationState.Conflict));

    public Task<IReadOnlyList<Reservation>> ListPendingAsync(
        ReservationWindow window,
        CancellationToken cancellationToken)
    {
        Lists++;

        IReadOnlyList<Reservation> pending =
        [
            .. held
                .Where(reservation => reservation.RecordingOutcome is null)
                .Where(reservation => reservation.State
                    is ReservationState.Scheduled or ReservationState.Conflict)
                .Where(reservation => reservation.IsPinned
                                      || (reservation.EndAt >= window.From && reservation.StartAt <= window.To))
                .OrderBy(reservation => reservation.StartAt)
                .ThenBy(reservation => reservation.Id.Value),
        ];

        if (Lists is 1 && ArrivesAfterTheFirstList.Count > 0)
        {
            held.AddRange(ArrivesAfterTheFirstList);
            ArrivesAfterTheFirstList.Clear();
        }

        return Task.FromResult(pending);
    }

    public Task<IReadOnlyList<ReservationAwaitingOutcome>> ListAwaitingOutcomeAsync(
        DateTime through,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<ReservationAwaitingOutcome>>(
        [
            .. held
                .Where(reservation => outcomes is null
                                      || !outcomes.Held.Any(outcome =>
                                          outcome.ReservationId.Equals(reservation.Id)
                                          && ReservationOutcomeKinds.Settling.Contains(outcome.Kind))
                                      || (reservation.RecordingOutcome is null && RefusedForASeat(reservation)))
                .Where(reservation => reservation.RecordingOutcome is RecordingOutcome.Failed
                                      || (reservation.RecordingOutcome is RecordingOutcome.Truncated
                                          && !StoppedOnlyByHandAgainst.Contains(reservation.Id))
                                      || (reservation.RecordingOutcome is RecordingOutcome.Complete
                                          && LeftScrambledAgainst.Contains(reservation.Id))
                                      || (reservation.RecordingOutcome is null
                                          && reservation.State
                                              is ReservationState.Scheduled or ReservationState.Conflict
                                          && reservation.EndAt <= through))
                .OrderBy(reservation => reservation.StartAt)
                .ThenBy(reservation => reservation.Id.Value)
                .Select(reservation => new ReservationAwaitingOutcome(
                    reservation,
                    RecordedAgainst.Contains(reservation.Id),
                    LeftScrambledAgainst.Contains(reservation.Id),
                    StoppedOnlyByHandAgainst.Contains(reservation.Id),
                    RefusedForASeat(reservation))),
        ]);

    private bool RefusedForASeat(Reservation reservation)
        => outcomes is not null
           && outcomes.Held.Any(outcome =>
               outcome.ReservationId.Equals(reservation.Id) && outcome.Kind is ReservationOutcomeKind.Competing);

    public HashSet<ReservationId> RecordedAgainst { get; } = [];

    public HashSet<ReservationId> LeftScrambledAgainst { get; } = [];

    public HashSet<ReservationId> StoppedOnlyByHandAgainst { get; } = [];

    public Task<IReadOnlyList<Reservation>> ListClaimedOverAsync(
        ReservationWindow window,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(window);

        return Task.FromResult<IReadOnlyList<Reservation>>(
        [
            .. held
                .Where(reservation => reservation.IsPinned)
                .Where(reservation => reservation.EndAt >= window.From && reservation.StartAt <= window.To)
                .OrderBy(reservation => reservation.StartAt)
                .ThenBy(reservation => reservation.Id.Value),
        ]);
    }

    public Task<IReadOnlyList<Reservation>> ListForRuleAsync(RuleId ruleId, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Reservation>>(
            [.. held.Where(reservation => ruleId.Equals(reservation.RuleId))]);

    public Task<IReadOnlyList<Reservation>> ListForBroadcastGroupAsync(
        BroadcastGroupKey key,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<Reservation>>(
            [.. held.Where(reservation => key.Equals(reservation.BroadcastGroupKey))]);

    public Task AddAsync(Reservation reservation, CancellationToken cancellationToken)
    {
        if (RefuseToAdd is { } refusal)
        {
            throw refusal;
        }

        Note($"add {reservation.Id.Value}");
        held.Add(reservation);

        return Task.CompletedTask;
    }

    public Task SaveAsync(Reservation reservation, CancellationToken cancellationToken)
    {
        Note($"save {reservation.Id.Value}");

        return Task.CompletedTask;
    }

    public Task<ReservationDiscard> DiscardAsync(
        ReservationId id,
        DateTime at,
        CancellationToken cancellationToken)
        => throw new NotSupportedException("Working out who records what never throws a reservation away.");

    public Task SaveAllAsync(IReadOnlyList<Reservation> reservations, CancellationToken cancellationToken)
    {
        if (RefuseToSave is { } refusal)
        {
            throw refusal;
        }

        foreach (Reservation reservation in reservations)
        {
            Note($"save {reservation.Id.Value}");
        }

        return Task.CompletedTask;
    }

    public Task WithdrawAsync(IReadOnlyList<Reservation> reservations, CancellationToken cancellationToken)
    {
        foreach (Reservation reservation in reservations)
        {
            Note($"withdraw {reservation.Id.Value}");
            held.Remove(reservation);
        }

        return Task.CompletedTask;
    }

    public void Standing(params Reservation[] reservations) => held.AddRange(reservations);

    private void Note(string what)
    {
        Wrote.Add(what);

        if (write is WatchedWrite { Open: false })
        {
            WroteOutsideAWrite.Add(what);
        }
    }
}

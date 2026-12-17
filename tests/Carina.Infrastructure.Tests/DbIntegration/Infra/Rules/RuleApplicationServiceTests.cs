using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Events;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Rules;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Rules;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RuleApplicationServiceTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 8, 24, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Ahead = Now.AddDays(20);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private const int Network = 4;

    private const int Carried = 32_736;

    private const int Listed = 3049;

    private static readonly DateTime FurtherAhead = Now.AddDays(24);

    private const int ListedElsewhere = 3149;

    private static readonly DateTime Replaced = Now.AddDays(40);

    private static readonly DateTime HeardBefore = Now.AddDays(-2);

    private static readonly DateTime HeardSince = Now.AddHours(-1);

    private readonly List<ServiceProvider> standingIn = [];

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using (AsyncServiceScope clearing = container.CreateAsyncScope())
        {
            await Context(clearing).Set<Reservation>().Where(reservation => reservation.RuleId != null).ExecuteDeleteAsync(Cancel);
            await Context(clearing).Set<Rule>().ExecuteDeleteAsync(Cancel);
        }

        await container.DisposeAsync();

        foreach (ServiceProvider standing in standingIn)
        {
            await standing.DisposeAsync();
        }
    }

    [Fact]
    public async Task AReservationARuleMadeIsInTheLedgerUnderTheRuleThatMadeIt()
    {
        Rule rule = Written(0x51, "keyword=upland");
        Programme taken = await SownAsync(9101, "an upland walk");
        Programme left = await SownAsync(9102, "a lowland drive");
        await VisitedAsync(VisitOutcome.Complete);
        await AddAsync(rule);

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            RuleApplicationRun run = await Applying(scope).EverythingAsync(Cancel);

            Assert.Contains(run.Made, made => made.SnapshotName == "an upland walk");
        }

        Reservation? found = await FindAsync(taken);

        Assert.NotNull(found);
        Assert.Equal(rule.Id, found.RuleId);
        Assert.Equal(ReservationState.Scheduled, found.State);
        Assert.Equal("an upland walk", found.SnapshotName);
        Assert.Equal(taken.StartsAt, found.ProgrammeStartsAt);
        Assert.Null(await FindAsync(left));
    }

    [Fact]
    public async Task AReservationWhoseProgrammeVanishedIsGoneFromTheLedgerAfterASweep()
    {
        Rule rule = Written(0x52, "keyword=moorland");
        Programme vanished = Sown(9201, "a moorland walk");
        Reservation standing = Standing(vanished, rule.Id);
        await VisitedAsync(VisitOutcome.Complete);
        await AddAsync(rule);
        await AddAsync(standing);

        Assert.NotNull(await FindAsync(vanished));

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            RuleApplicationRun run = await Applying(scope).EverythingAsync(Cancel);

            Assert.Contains(run.Withdrawn, gone => gone.Id.Equals(standing.Id));
        }

        Assert.Null(await FindAsync(vanished));
    }

    [Fact]
    public async Task AReservationTheStreamCouldNotBeCollectedForIsStillInTheLedgerAfterASweep()
    {
        Rule rule = Written(0x53, "keyword=marshland");
        Programme kept = Sown(9301, "a marshland walk");
        Reservation standing = Standing(kept, rule.Id);
        await VisitedAsync(VisitOutcome.Incomplete);
        await AddAsync(rule);
        await AddAsync(standing);

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            RuleApplicationRun run = await Applying(scope).EverythingAsync(Cancel);

            Assert.DoesNotContain(run.Withdrawn, gone => gone.Id.Equals(standing.Id));
        }

        Assert.NotNull(await FindAsync(kept));
    }

    [Fact]
    public async Task DroppingARuleTakesItsReservationsOutOfTheLedgerBeforeTheRuleItselfGoes()
    {
        Rule rule = Written(0x54, "keyword=heathland");
        Programme going = Sown(9401, "a heathland walk");
        Reservation standing = Standing(going, rule.Id);
        await VisitedAsync(VisitOutcome.Complete);
        await AddAsync(rule);
        await AddAsync(standing);

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            IReadOnlyList<Reservation> dropped = await Applying(scope).DroppedAsync(rule.Id, Cancel);

            Assert.Contains(dropped, gone => gone.Id.Equals(standing.Id));
        }

        Assert.Null(await FindAsync(going));

        await using AsyncServiceScope removing = container.CreateAsyncScope();
        IRuleRepository repository = Rules(removing);
        await repository.RemoveAsync((await repository.FindAsync(rule.Id, Cancel))!, Cancel);

        Assert.Null(await repository.FindAsync(rule.Id, Cancel));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(30)]
    public async Task AProgrammeWhoseStartMovedKeepsTheOneReservationTheRuleMadeForIt(int minutes)
    {
        int carried = 9500 + minutes;
        Rule rule = Written(0x55 + minutes, $"keyword=woodland{minutes}");
        Reservation standing = Standing(Sown(carried, $"a woodland{minutes} walk"), rule.Id);
        await SownAsync(carried, $"a woodland{minutes} walk", Ahead.AddMinutes(minutes));
        await VisitedAsync(VisitOutcome.Complete);
        await AddAsync(rule);
        await AddAsync(standing);

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            RuleApplicationRun run = await Applying(scope).EverythingAsync(Cancel);

            Assert.Empty(run.Made);
            Assert.DoesNotContain(run.Withdrawn, gone => gone.Id.Equals(standing.Id));
        }

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        EventId eventId = new(carried);
        List<ReservationId> held = await Context(reading).Set<Reservation>()
            .Where(reservation => reservation.EventId == eventId)
            .Select(reservation => reservation.Id)
            .ToListAsync(Cancel);

        Assert.Equal([standing.Id], held);
    }

    [Fact]
    public async Task RetiringARuleLeavesNoStandingReservationBehindThatNothingOwnsAnyMore()
    {
        Rule going = Written(0x71, "keyword=upland");
        Rule staying = Written(0x72, "keyword=upland");
        await AddAsync(going);
        await AddAsync(staying);

        Reservation standing = await StandingAsync(9201, going.Id);
        Reservation recording = await ClaimedAsync(await StandingAsync(9202, going.Id));
        Reservation cancelled = await StandingAsync(9203, going.Id, ReservationState.Cancelled);
        Reservation another = await StandingAsync(9204, staying.Id);

        await using (AsyncServiceScope scope = StandingInWithEveryServiceTunable())
        {
            Assert.NotNull(await Applying(scope).RetiredAsync(going.Id, Cancel));
        }

        Assert.Null(await FindAsync(standing.Id));
        Assert.NotNull(await FindAsync(recording.Id));
        Assert.NotNull(await FindAsync(cancelled.Id));
        Assert.Equal(staying.Id, (await FindAsync(another.Id))!.RuleId);
        Assert.Empty(await OrphanedAndStandingAmongAsync(standing, recording, cancelled, another));
        Assert.Null(await ReadRuleAsync(going.Id));
        Assert.NotNull(await ReadRuleAsync(staying.Id));
    }

    [Fact]
    public async Task WhatIsKeptWhenTheRuleGoesIsLetGoOfItBeforeTheRuleIsTakenAway()
    {
        Rule going = Written(0x78, "keyword=upland");
        await AddAsync(going);
        Reservation recording = await ClaimedAsync(await StandingAsync(9211, going.Id));
        Reservation cancelled = await StandingAsync(9212, going.Id, ReservationState.Cancelled);

        await using (AsyncServiceScope scope = StandingInWithEveryServiceTunable())
        {
            Assert.NotNull(await Applying(scope).RetiredAsync(going.Id, Cancel));
        }

        Reservation? kept = await FindAsync(recording.Id);
        Reservation? held = await FindAsync(cancelled.Id);

        Assert.NotNull(kept);
        Assert.Null(kept.RuleId);
        Assert.True(kept.IsPinned);
        Assert.NotNull(held);
        Assert.Null(held.RuleId);
        Assert.Equal(ReservationState.Cancelled, held.State);
        Assert.Null(await ReadRuleAsync(going.Id));
    }

    [Fact]
    public async Task RetiringARuleWhoseReservationChangedElsewhereAfterItWasReadStillTakesItAway()
    {
        Rule going = Written(0x76, "keyword=upland");
        await AddAsync(going);
        Reservation standing = await StandingAsync(9241, going.Id);

        await using (AsyncServiceScope scope = StandingInWithEveryServiceTunable())
        {
            await Reservations(scope).FindAsync(standing.Id, Cancel);
            await ChangedElsewhereAsync(standing.Id);

            Assert.NotNull(await Applying(scope).RetiredAsync(going.Id, Cancel));
        }

        Assert.Null(await FindAsync(standing.Id));
        Assert.Null(await ReadRuleAsync(going.Id));
    }

    [Fact]
    public async Task SwitchingARuleOffWhenItsReservationChangedElsewhereAfterItWasReadStillPullsItBack()
    {
        Rule going = Written(0x77, "keyword=upland");
        await AddAsync(going);
        Reservation standing = await StandingAsync(9251, going.Id);
        await VisitedAsync(VisitOutcome.Complete);

        await using (AsyncServiceScope scope = StandingInWithEveryServiceTunable())
        {
            await Reservations(scope).FindAsync(standing.Id, Cancel);
            await ChangedElsewhereAsync(standing.Id);

            IReadOnlyList<Reservation> dropped = await Applying(scope).DroppedAsync(going.Id, Cancel);

            Assert.Equal([standing.Id], dropped.Select(reservation => reservation.Id));
        }

        Assert.Null(await FindAsync(standing.Id));
    }

    [Fact]
    public async Task ARuleThatIsNotThereLeavesTheLedgerAsItWas()
    {
        Rule staying = Written(0x74, "keyword=upland");
        await AddAsync(staying);
        Reservation standing = await StandingAsync(9221, staying.Id);

        await using (AsyncServiceScope scope = StandingInWithEveryServiceTunable())
        {
            Assert.Null(await Applying(scope).RetiredAsync(
                new RuleId(new Guid("000000ff-0000-0000-0000-000000000000")),
                Cancel));
        }

        Assert.Equal(staying.Id, (await FindAsync(standing.Id))!.RuleId);
        Assert.NotNull(await ReadRuleAsync(staying.Id));
    }

    [Fact]
    public async Task ARuleTakesTheProgrammeThatReplacedAnOlderOneAndNotTheOneItReplaced()
    {
        Rule rule = Written(0x91, "keyword=heath");
        Programme old = await SownAsync(9901, "an old heath walk", Replaced, HeardBefore);
        Programme replacing = await SownAsync(9902, "a new heath walk", Replaced, HeardSince);
        await VisitedAsync(VisitOutcome.Complete);
        await AddAsync(rule);

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            RuleRehearsal rehearsed = (await Applying(scope).RehearsedAsync(rule, Cancel))!;

            Assert.Equal([replacing.EventId.Value], [.. rehearsed.Taking.Select(take => take.Programme.EventId.Value)]);

            RuleApplicationRun run = await Applying(scope).EverythingAsync(Cancel);

            Assert.Contains(run.Made, made => made.EventId.Equals(replacing.EventId));
            Assert.DoesNotContain(run.Made, made => made.EventId.Equals(old.EventId));
        }

        Assert.NotNull(await FindAsync(replacing));
        Assert.Null(await FindAsync(old));
    }

    [Fact]
    public async Task WhatARuleReservedForAProgrammeSinceReplacedIsWithdrawnButNotWhatIsRecordingOrWasMadeByHand()
    {
        Rule rule = Written(0x92, "keyword=fen");
        Programme withdrawn = await SownAsync(9911, "an old fen walk", Replaced.AddHours(3), HeardBefore);
        await SownAsync(9912, "a new fen walk", Replaced.AddHours(3), HeardSince);
        Programme recorded = await SownAsync(9913, "an old fen ride", Replaced.AddHours(6), HeardBefore);
        await SownAsync(9914, "a new fen ride", Replaced.AddHours(6), HeardSince);
        Programme byHand = await SownAsync(9915, "an old fen sail", Replaced.AddHours(9), HeardBefore);
        await SownAsync(9916, "a new fen sail", Replaced.AddHours(9), HeardSince);
        Reservation leaving = Standing(withdrawn, rule.Id);
        Reservation recording = Standing(recorded, rule.Id);
        Reservation madeByHand = Standing(byHand, null);
        await VisitedAsync(VisitOutcome.Complete);
        await AddAsync(rule);
        await AddAsync(leaving);
        await AddAsync(recording);
        await ClaimedAsync(recording);
        await AddAsync(madeByHand);

        await using (AsyncServiceScope scope = StandingInTunedToTheListedService())
        {
            RuleApplicationRun run = await Applying(scope).EverythingAsync(Cancel);

            Assert.Contains(run.Withdrawn, gone => gone.Id.Equals(leaving.Id));
            Assert.DoesNotContain(run.Withdrawn, gone => gone.Id.Equals(recording.Id));
            Assert.DoesNotContain(run.Withdrawn, gone => gone.Id.Equals(madeByHand.Id));
        }

        Assert.Null(await FindAsync(leaving.Id));
        Assert.Equal(rule.Id, (await FindAsync(recording.Id))!.RuleId);
        Assert.Equal(ReservationState.Scheduled, (await FindAsync(madeByHand.Id))!.State);
    }

    private AsyncServiceScope StandingInTunedToTheListedService()
    {
        TuningByService tuning = new();
        tuning.Answer(Listed, TuningParameters.Terrestrial(41));

        ServiceProvider standing = database.Infrastructure(replace =>
        {
            replace.AddSingleton<IBroadcastStreamDirectory>(new HeldStreams([Terrestrial(Listed)]));
            replace.AddSingleton<IBroadcastServiceRepository>(new HeldServices());
            replace.AddSingleton<IRecordingRepository>(new NoRecordings());
            replace.AddSingleton<ITunerCapacityDirectory>(new HeldSeating(Seats()));
            replace.AddSingleton<IServiceTuningDirectory>(tuning);
            replace.AddSingleton<IAppEventPublisher>(new SilentEvents());
            replace.AddSingleton<TimeProvider>(new FixedClock(Now));
        });
        standingIn.Add(standing);

        return standing.CreateAsyncScope();
    }

    private static RuleApplicationService Applying(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<RuleApplicationService>();

    private async Task<Programme> SownAsync(
        int carried,
        string name,
        DateTime? startsAt = null,
        DateTime? lastHeardAt = null)
    {
        Programme programme = Sown(carried, name, revision: 0, startsAt: startsAt, lastHeardAt: lastHeardAt);

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Programmes(scope).AddAsync(programme, Cancel);

        return programme;
    }

    private static Programme Sown(
        int carried,
        string name,
        long revision = 1,
        DateTime? startsAt = null,
        DateTime? lastHeardAt = null)
        => Programme.Rehydrate(
            new ProgrammeId(new NetworkId(Network), new ServiceId(Listed), new EventId(carried)),
            new TransportStreamId(Carried),
            startsAt ?? Ahead,
            (startsAt ?? Ahead).AddHours(1),
            name,
            "what it is about",
            false,
            Now,
            revision: revision,
            lastHeardAt: lastHeardAt);

    private static Reservation Standing(Programme programme, RuleId? ruleId)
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

    private async Task AddAsync(Rule rule)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Rules(scope).AddAsync(rule, Cancel);
    }

    private async Task AddAsync(Reservation reservation)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Reservations(scope).AddAsync(reservation, Cancel);
    }

    private async Task VisitedAsync(VisitOutcome outcome)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Visits(scope).SaveAsync(
            StreamVisit.Record(
                new NetworkId(Network),
                new TransportStreamId(Carried),
                outcome,
                Now.AddHours(-1),
                TimeSpan.FromSeconds(30)),
            Cancel);
    }

    private async Task<Reservation?> FindAsync(Programme programme)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Reservations(scope).FindByProgrammeAsync(
            new ProgrammeRef(programme.NetworkId, programme.ServiceId, programme.EventId, programme.StartsAt),
            Cancel);
    }

    private static Rule Written(int identifier, string query)
        => Rule.Draft(
            new RuleId(new Guid($"{identifier:x8}-0000-0000-0000-000000000000")),
            $"rule {identifier:x}",
            new RuleQuery(query),
            Priority.Default,
            true,
            Margin.None,
            Margin.None,
            Now.AddDays(-30));

    private static TunerCapacity Seats()
        => new(
            [
                .. Enumerable.Range(0, 8).Select(index =>
                    new TunerSeat($"seat{index}", BroadcastReception.Of(TunerKind.Terrestrial), Faulted: false)),
            ],
            []);

    private static BroadcastStream Terrestrial(int listed)
        => new(
            new NetworkId(Network),
            new TransportStreamId(Carried),
            TuningParameters.Terrestrial(41),
            [new ServiceId(listed)]);

    private static CarinaDbContext Context(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<CarinaDbContext>();

    private static IProgrammeRepository Programmes(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IProgrammeRepository>();

    private static IReservationRepository Reservations(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IReservationRepository>();

    private static IRuleRepository Rules(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IRuleRepository>();

    private static IStreamVisitRepository Visits(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IStreamVisitRepository>();

    private async Task<IReadOnlyList<Guid>> OrphanedAndStandingAmongAsync(params Reservation[] made)
    {
        ReservationId[] asked = [.. made.Select(reservation => reservation.Id)];

        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Context(scope).Set<Reservation>()
            .Where(reservation => asked.Contains(reservation.Id))
            .Where(reservation => reservation.RuleId == null)
            .Where(reservation => reservation.StartedAt == null)
            .Where(reservation => reservation.State == ReservationState.Scheduled
                                  || reservation.State == ReservationState.Conflict)
            .Select(reservation => reservation.Id.Value)
            .ToListAsync(Cancel);
    }

    private AsyncServiceScope StandingInWithEveryServiceTunable()
    {
        TuningByService tuning = new() { Otherwise = Tunable() };

        ServiceProvider standing = database.Infrastructure(replace =>
        {
            replace.AddSingleton<IBroadcastStreamDirectory>(new HeldStreams([Terrestrial(ListedElsewhere)]));
            replace.AddSingleton<IBroadcastServiceRepository>(new HeldServices());
            replace.AddSingleton<IRecordingRepository>(new NoRecordings());
            replace.AddSingleton<ITunerCapacityDirectory>(new HeldSeating(Seats()));
            replace.AddSingleton<IServiceTuningDirectory>(tuning);
            replace.AddSingleton<IAppEventPublisher>(new SilentEvents());
            replace.AddSingleton<TimeProvider>(new FixedClock(Now));
        });
        standingIn.Add(standing);

        return standing.CreateAsyncScope();
    }

    private async Task<Reservation> ClaimedAsync(Reservation reservation)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.True(await Contract(scope).ClaimAsync(
            reservation.Id,
            Now.AddMinutes(-3),
            Cancel));

        return reservation;
    }

    private async Task<Reservation> StandingAsync(
        int carried,
        RuleId ruleId,
        ReservationState state = ReservationState.Scheduled)
    {
        DateTime opens = FurtherAhead.AddHours(carried % 32);
        Reservation reservation = Reservation.Rehydrate(
            ReservationId.New(),
            new ProgrammeRef(
                new NetworkId(Network),
                new ServiceId(ListedElsewhere),
                new EventId(carried),
                opens),
            ruleId,
            Priority.Default,
            opens,
            opens.AddHours(1),
            true,
            Margin.None,
            Margin.None,
            new ProgrammeSnapshot(
                $"a broadcast {carried}",
                "what it is about",
                string.Empty,
                [],
                Now,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            state,
            null,
            null,
            false,
            [],
            false,
            null,
            false,
            null,
            Now,
            state is ReservationState.Cancelled ? ReservationCancellation.ByHand : null);

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Reservations(scope).AddAsync(reservation, Cancel);

        return reservation;
    }

    private async Task ChangedElsewhereAsync(ReservationId id)
    {
        await using AsyncServiceScope elsewhere = container.CreateAsyncScope();
        IReservationRepository repository = Reservations(elsewhere);
        Reservation found = (await repository.FindAsync(id, Cancel))!;
        found.Reprioritise(new Priority(55));
        await repository.SaveAllAsync([found], Cancel);
    }

    private async Task<Reservation?> FindAsync(ReservationId id)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Reservations(scope).FindAsync(id, Cancel);
    }

    private async Task<Rule?> ReadRuleAsync(RuleId id)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Rules(scope).FindAsync(id, Cancel);
    }

    private static TuningResolution Tunable()
        => TuningResolution.Tunable(
            new CandidateChannelId(Guid.NewGuid()),
            TuningParameters.Terrestrial(41),
            impaired: false);

    private static IReservationRecordingContract Contract(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IReservationRecordingContract>();
}

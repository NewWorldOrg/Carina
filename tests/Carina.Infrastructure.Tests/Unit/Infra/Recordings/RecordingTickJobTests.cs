using Carina.Domain.Driver;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Recordings;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Puppis.Contracts;

using static Carina.Infrastructure.Tests.Fixtures.Recordings.RecordingTickFixture;

using HeldRecordings = Carina.Infrastructure.Tests.Fixtures.Recordings.HeldRecordings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class RecordingTickJobTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task TheLoopTicksOnceItsFirstWaitIsOverAndKeepsTickingAfterThat()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        var driver = new RecordingDriver();
        using RecordingTickJob job = Job(
            Holding(Due(1)),
            recordings,
            driver,
            clock,
            new RecordingSettings(
                TimeSpan.FromMinutes(3),
                TimeSpan.FromMinutes(2),
                TimeSpan.FromMinutes(4),
                new OutputRoot("primary"),
                TimeSpan.FromMinutes(5)));
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => driver.Started.Count >= 2, "the loop never ticked twice");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(2)], clock.Waits.Take(2).ToArray());
    }

    [Fact]
    public async Task ATickThatThrowsStillLetsTheNextOneStart()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings { Refusing = new InvalidOperationException("the ledger is gone") };
        var driver = new RecordingDriver();
        using RecordingTickJob job = Job(Holding(Due(1)), recordings, driver, clock);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => recordings.Listings >= 3, "the loop stopped at the first tick that threw");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.True(recordings.Listings >= 3);
    }

    [Fact]
    public async Task TheLoopStopsWhenItIsAskedTo()
    {
        var recordings = new HeldRecordings();
        using RecordingTickJob job = Job(Holding(), recordings, new RecordingDriver(), new HurriedTicks());
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => recordings.Listings >= 1, "the loop never ticked");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        int reached = recordings.Listings;

        await Task.Delay(50, Cancel);

        Assert.Equal(reached, recordings.Listings);
    }

    [Fact]
    public async Task ATickThatDidSomethingSaysSoAndOneThatDidNothingStaysQuiet()
    {
        var spoke = new WhatWasSaid();
        var idle = new WhatWasSaid();

        await Ticked(Once(Due(1)), spoke, until: (said, _) => said.Lines.Count >= 1);
        await Ticked(Holding(), idle, until: (_, ledger) => ledger.Listings >= 2);

        Assert.Contains(spoke.Lines, line => line.StartsWith("Debug:", StringComparison.Ordinal));
        Assert.Empty(idle.Lines);

        Assert.Equal(1, spoke.Counted("Started"));
        Assert.Equal(0, spoke.Counted("Stopped"));
        Assert.Equal(0, spoke.Counted("Refused"));
        Assert.Equal(0, spoke.Counted("Unconfirmed"));
    }

    [Fact]
    public async Task EveryReservationThatDidNotStartIsNamedOnItsOwnLine()
    {
        var said = new WhatWasSaid();
        PlannedReservations reservations = Once(Due(1), Due(2));
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(new DriverProblem("noDeviceFree", [])),
        };

        await Ticked(reservations, said, driver, (spoken, _) => spoken.Lines.Count >= 3);

        Assert.Equal(2, said.Lines.Count(line => line.StartsWith("Warning:", StringComparison.Ordinal)));
        Assert.Single(said.Lines, line => line.StartsWith("Debug:", StringComparison.Ordinal));
        Assert.Equal(2, said.Counted("Refused"));
        Assert.Equal(0, said.Counted("Started"));
    }

    [Fact]
    public async Task AReservationThatDidNotStartIsNamedWithWhatRefusedIt()
    {
        WrittenLines log = new();
        RecordingTick due = Due(1);
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(new DriverProblem("noDeviceFree", [])),
        };

        await Ticked(Once(due), log, driver, written => written.At(LogLevel.Warning).Count >= 1);

        WrittenLine warned = Assert.Single(log.At(LogLevel.Warning));

        Assert.Null(warned.Thrown);
        Assert.Equal(due.Id.Value, warned.Value("Reservation"));
        Assert.Equal(RecordingRefusalKind.TunerContended, warned.Value("Kind"));
        Assert.Equal("noDeviceFree", warned.Value("Note"));
    }

    [Fact]
    public async Task AReservationRefusedTheSameWayTickAfterTickIsAWarningOnceAndQuietAfterThat()
    {
        WrittenLines log = new();
        RecordingTick due = Due(1);
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the socket was not there"),
        };

        await Ticked(
            Holding(due),
            log,
            driver,
            written => written.Saying("was due and did not start").Count >= 3);

        IReadOnlyList<WrittenLine> told = log.Saying("was due and did not start");

        Assert.Equal(LogLevel.Warning, told[0].Level);
        Assert.Equal("the socket was not there", told[0].Value("Note"));
        Assert.All(told.Skip(1), line => Assert.Equal(LogLevel.Debug, line.Level));
        Assert.All(told, line => Assert.Equal(due.Id.Value, line.Value("Reservation")));
        Assert.DoesNotContain(log.Kept, line => line.Level is LogLevel.Information);
    }

    [Fact(DisplayName = "a reservation refused the same way on ticks that are not consecutive, with ticks between on which it waits, is a warning once")]
    public async Task AReservationRefusedTheSameWayOnTicksThatAreNotConsecutiveIsAWarningOnce()
    {
        WrittenLines log = new();
        RecordingTick due = Due(1);
        PlannedReservations reservations = Holding(due);
        RefusalLedger ledger = new RefusalLedger().Knowing(due);
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Refused(new DriverProblem(SessionRefusalTitles.NoLock, [])),
        };
        long moment = Airs.Ticks;

        using RecordingTickJob job = Job(
            reservations,
            new HeldRecordings(),
            driver,
            new HurriedTicks(),
            log: log,
            ledger: ledger,
            at: () => new DateTime(Interlocked.Read(ref moment), DateTimeKind.Utc));
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(
            () => log.Saying("was due and did not start").Count >= 1,
            "the first refusal was never written down");

        int ticksAtTheFirstRefusal = reservations.AskedAhead.Count;

        await Eventually.Happens(
            () => reservations.AskedAhead.Count >= ticksAtTheFirstRefusal + 3,
            "the loop never ticked while the reservation waited");

        Assert.Single(log.Saying("was due and did not start"));

        int ticksWhenTriedAgain = reservations.AskedAhead.Count;
        Interlocked.Exchange(ref moment, (Airs + RetryPolicy.Default.BetweenAttempts).Ticks);

        await Eventually.Happens(
            () => log.Saying("was due and did not start").Count >= 2,
            "the start was never tried again");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        IReadOnlyList<WrittenLine> told = log.Saying("was due and did not start");

        Assert.True(ticksWhenTriedAgain >= ticksAtTheFirstRefusal + 3);
        Assert.Equal(LogLevel.Warning, told[0].Level);
        Assert.All(told.Skip(1), line => Assert.Equal(LogLevel.Debug, line.Level));
        Assert.All(told, line => Assert.Equal(due.Id.Value, line.Value("Reservation")));
    }

    [Fact(DisplayName = "a reservation that did not start because the driver could not be reached carries the exception of the call")]
    public async Task AReservationThatDidNotStartBecauseTheDriverCouldNotBeReachedCarriesTheExceptionOfTheCall()
    {
        WrittenLines log = new();
        RecordingTick due = Due(1);
        var cause = new IOException("the pipe broke");
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the socket was not there", cause),
            HoldsWhatItStarted = false,
        };

        await Ticked(Once(due), log, driver, written => written.At(LogLevel.Warning).Count >= 1);

        WrittenLine warned = Assert.Single(log.At(LogLevel.Warning));

        Assert.Same(cause, warned.Thrown);
        Assert.Equal(RecordingRefusalKind.DriverUnreachable, warned.Value("Kind"));
    }

    [Fact]
    public async Task AReservationRefusedADifferentWayIsAWarningAgain()
    {
        WrittenLines log = new();
        RecordingTick due = Due(1);
        var driver = new RecordingDriver
        {
            RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the socket was not there"),
        };

        await Ticked(
            Holding(due),
            log,
            driver,
            written =>
            {
                if (written.At(LogLevel.Warning).Count >= 1)
                {
                    driver.RefusesToStart = DriverCall<SessionSnapshot>.Unreachable("the driver did not answer");
                }

                return written.At(LogLevel.Warning).Count >= 2;
            });

        Assert.Equal(
            ["the socket was not there", "the driver did not answer"],
            log.At(LogLevel.Warning).Take(2).Select(line => line.Only("Note")));
    }

    [Fact]
    public async Task AStartThatThrewIsLeftToTheLineTheRoundWroteForIt()
    {
        WrittenLines log = new();
        var recordings = new HeldRecordings
        {
            RefusingToAdd = new InvalidOperationException("the ledger would not take it"),
        };

        await Ticked(
            Holding(Due(1)),
            log,
            new RecordingDriver(),
            written => written.Saying("did not start").Count >= 2,
            recordings);

        Assert.Empty(log.Saying("was due and did not start"));
        Assert.Empty(log.Kept);
    }

    private static async Task Ticked(
        PlannedReservations reservations,
        WrittenLines log,
        RecordingDriver driver,
        Func<WrittenLines, bool> until,
        HeldRecordings? recordings = null)
    {
        using RecordingTickJob job = Job(
            reservations,
            recordings ?? new HeldRecordings(),
            driver,
            new HurriedTicks(),
            log: log);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => until(log), "the loop never got as far as the tick this test is about");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);
    }

    private static async Task Ticked(
        PlannedReservations reservations,
        WhatWasSaid said,
        RecordingDriver? driver = null,
        Func<WhatWasSaid, HeldRecordings, bool>? until = null)
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        RecordingDriver held = driver ?? new RecordingDriver();
        using RecordingTickJob job = Job(reservations, recordings, held, clock, said: said);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(
            () => (until ?? ((spoken, _) => spoken.Lines.Count >= 1))(said, recordings),
            "the loop never got as far as the tick this test is about");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);
    }

    [Fact]
    public async Task ATickThatStartedARecordingAsksForTheAllocationToBeSettledAgain()
    {
        var clock = new HurriedTicks();
        var driver = new RecordingDriver();
        var notices = new CountedNotices();
        using RecordingTickJob job = Job(
            Once(Due(1)),
            new HeldRecordings(),
            driver,
            clock,
            notices: notices);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => driver.Started.Count >= 1, "the loop never started a recording");
        await Eventually.Happens(() => notices.Nudged.Count >= 1, "the tick that started one asked for nothing");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([RecalculationTrigger.RecordingStarted], notices.Nudged.Distinct());
    }

    [Fact]
    public async Task ATickThatStoppedARecordingAsksForTheAllocationToBeSettledAgain()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), Airs));
        var driver = new RecordingDriver();
        var notices = new CountedNotices();
        using RecordingTickJob job = Job(Holding(), recordings, driver, clock, notices: notices);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => notices.Nudged.Count >= 1, "the tick that stopped one asked for nothing");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([RecalculationTrigger.RecordingEnded], notices.Nudged.Distinct());
    }

    [Fact]
    public async Task ATickThatFollowedARecordingPastItsEndAsksForTheAllocationToBeSettledAgain()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        ReservationId standingFor = ReservationId.New();
        Recording running = InFlight(Airs, Airs.AddMinutes(30), reservationId: standingFor);
        recordings.Rows.Add(running);
        var notices = new CountedNotices();
        var events = new SilentEvents();
        using RecordingTickJob job = Job(
            Holding(Due(9, startedAt: Airs) with { Id = standingFor }),
            recordings,
            new RecordingDriver(),
            clock,
            notices: notices,
            events: events,
            guide: RunningUntil(Airs.AddMinutes(45)));
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => notices.Nudged.Count >= 1, "the tick that followed one asked for nothing");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([RecalculationTrigger.RecordingExtended], notices.Nudged.Distinct());
        Assert.Equal(Airs.AddMinutes(45), running.ExpectedWindowEnd);
        Assert.Contains(AppEventName.Reservations, events.Signalled);
    }

    [Fact]
    public async Task ATickThatStartedAndStoppedNothingAsksForNothing()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        var notices = new CountedNotices();
        using RecordingTickJob job = Job(Holding(), recordings, new RecordingDriver(), clock, notices: notices);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => recordings.Listings >= 2, "the loop never ticked twice");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Empty(notices.Nudged);
    }

    [Fact]
    public async Task ATickThatStartedARecordingTellsTheScreensTheRecordingsAndTheReservationsMoved()
    {
        var clock = new HurriedTicks();
        var driver = new RecordingDriver();
        var events = new SilentEvents();
        using RecordingTickJob job = Job(
            Once(Due(1)),
            new HeldRecordings(),
            driver,
            clock,
            events: events);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => driver.Started.Count >= 1, "the loop never started a recording");
        await Eventually.Happens(() => events.Signalled.Count >= 2, "the tick that started one told the screens nothing");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([AppEventName.Recordings, AppEventName.Reservations], events.Signalled.Distinct());
    }

    [Fact]
    public async Task ATickThatStoppedARecordingTellsTheScreensTheRecordingsMoved()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        recordings.Rows.Add(InFlight(Airs.AddMinutes(-30), Airs));
        var events = new SilentEvents();
        using RecordingTickJob job = Job(Holding(), recordings, new RecordingDriver(), clock, events: events);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => events.Signalled.Count >= 1, "the tick that stopped one told the screens nothing");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Equal([AppEventName.Recordings], events.Signalled.Distinct());
    }

    [Fact]
    public async Task ATickThatStartedAndStoppedNothingTellsTheScreensNothing()
    {
        var clock = new HurriedTicks();
        var recordings = new HeldRecordings();
        var events = new SilentEvents();
        using RecordingTickJob job = Job(Holding(), recordings, new RecordingDriver(), clock, events: events);
        using var stopping = new CancellationTokenSource();

        await job.StartAsync(stopping.Token);
        await Eventually.Happens(() => recordings.Listings >= 2, "the loop never ticked twice");
        await stopping.CancelAsync();
        await job.StopAsync(Cancel);

        Assert.Empty(events.Signalled);
    }

    private static PlannedReservations Holding(params RecordingTick[] ticks)
        => new PlannedReservations().Holding(ticks);

    private static PlannedReservations Once(params RecordingTick[] ticks)
    {
        PlannedReservations reservations = Holding(ticks);
        reservations.DueOnlyOnce = true;

        return reservations;
    }

    private static RecordingTickJob Job(
        PlannedReservations reservations,
        HeldRecordings recordings,
        RecordingDriver driver,
        TimeProvider clock,
        RecordingSettings? settings = null,
        WhatWasSaid? said = null,
        CountedNotices? notices = null,
        SilentEvents? events = null,
        HeldProgrammes? guide = null,
        WrittenLines? log = null,
        RefusalLedger? ledger = null,
        Func<DateTime>? at = null)
    {
        RecordingSettings held = settings ?? RecordingSettings.Default;
        var services = new ServiceCollection();

        services.AddScoped(_ =>
        {
            DiskPrecheckService disks = DiskPlacing.Service(driver, clock, settings: held);
            var programmes = new HeldProgrammes();
            RefusalLedger kept = ledger ?? new RefusalLedger();

            return new RecordingRound(
                reservations,
                recordings,
                programmes,
                new ResolvedTuning(Terrestrial),
                kept.Disks,
                disks,
                driver,
                new ProgramExtensionFollower(
                    recordings,
                    guide ?? new HeldProgrammes(),
                    driver,
                    new EndsAlreadyAsked(),
                    held,
                    NullLogger<ProgramExtensionFollower>.Instance),
                kept.Reporter,
                kept.Retries(programmes, disks, held),
                held,
                new HeldMoment(at?.Invoke() ?? Airs),
                new TroublesAlreadyTold(),
                NullLogger<RecordingRound>.Instance);
        });

        return new RecordingTickJob(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            held,
            notices ?? new CountedNotices(),
            events ?? new SilentEvents(),
            clock,
            log?.For<RecordingTickJob>() ?? (said is null ? NullLogger<RecordingTickJob>.Instance : said.Logger()));
    }

    private sealed class WhatWasSaid
    {
        private readonly List<string> lines = [];

        private readonly List<KeyValuePair<string, object?>> counted = [];

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (lines)
                {
                    return [.. lines];
                }
            }
        }

        public ILogger<RecordingTickJob> Logger() => new Listening(this);

        public int? Counted(string name)
        {
            lock (lines)
            {
                foreach (KeyValuePair<string, object?> pair in counted)
                {
                    if (pair.Key == name && pair.Value is int number)
                    {
                        return number;
                    }
                }
            }

            return null;
        }

        private void Heard(string line, IEnumerable<KeyValuePair<string, object?>>? named)
        {
            lock (lines)
            {
                lines.Add(line);

                if (named is not null)
                {
                    counted.AddRange(named);
                }
            }
        }

        private sealed class Listening(WhatWasSaid said) : ILogger<RecordingTickJob>
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
                => said.Heard(
                    $"{logLevel}: {formatter(state, exception)}",
                    state as IEnumerable<KeyValuePair<string, object?>>);
        }
    }

    private sealed class HurriedTicks : TimeProvider
    {
        private readonly List<TimeSpan> waits = [];

        public IReadOnlyList<TimeSpan> Waits
        {
            get
            {
                lock (waits)
                {
                    return [.. waits];
                }
            }
        }

        public override DateTimeOffset GetUtcNow() => Airs;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            lock (waits)
            {
                waits.Add(dueTime);
            }

            return base.CreateTimer(callback, state, TimeSpan.FromMilliseconds(1), period);
        }
    }
}

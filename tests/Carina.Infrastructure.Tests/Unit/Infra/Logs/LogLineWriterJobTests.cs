using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using LineLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineWriterJobTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    [Fact(DisplayName = "FR-001: the lines held are written together once a second")]
    public async Task TheLinesHeldAreWrittenTogetherOnceASecond()
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(3);

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");

        Assert.Empty(machine.Lines.Writes);

        machine.Clock.Turn(Second);
        await machine.Written(1, "the lines held were never written");
        await machine.WaitingAgain("the writer never came back from writing");

        Assert.Equal([Second], machine.Clock.Waiting);

        await job.StopAsync(Cancel);

        Assert.Equal(lines, Assert.Single(machine.Lines.Writes));
    }

    [Fact(DisplayName = "FR-001: 200 lines held are written without waiting for the second")]
    public async Task TwoHundredLinesAreWrittenWithoutWaitingForTheSecond()
    {
        Loop machine = new();

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        LogLine[] lines = machine.Said(LogLineBuffer.BatchSize);
        await machine.Written(1, "a full batch was never written");
        await job.StopAsync(Cancel);

        Assert.Equal(lines, Assert.Single(machine.Lines.Writes));
    }

    [Fact(DisplayName = "FR-001: more lines than a batch are written 200 at a time, oldest first")]
    public async Task MoreLinesThanABatchAreWrittenTwoHundredAtATime()
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(LogLineBuffer.BatchSize + 50);

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.Written(2, "the lines held were never written");
        await job.StopAsync(Cancel);

        Assert.Equal(
            [LogLineBuffer.BatchSize, 50],
            machine.Lines.Writes.Select(written => written.Count));
        Assert.Equal(lines, machine.Lines.Writes.SelectMany(written => written));
    }

    [Fact(DisplayName = "FR-001: lines that could not be written are held and written once the database takes them again")]
    public async Task LinesThatCouldNotBeWrittenAreHeldAndWrittenLater()
    {
        Loop machine = new();
        machine.Lines.Refusing = true;
        LogLine[] lines = machine.Said(3);

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Attempted(1, "the writer never tried");
        await machine.WaitingAgain("the writer never came back from the refusal");

        Assert.Equal(3, machine.Buffer.Count);

        machine.Lines.Refusing = false;
        machine.Clock.Turn(Second);
        await machine.Written(1, "the lines held were never written");
        await job.StopAsync(Cancel);

        Assert.Equal(lines, Assert.Single(machine.Lines.Writes));
        Assert.Single(machine.Heard.Warnings);
    }

    [Fact(DisplayName = "FR-001: while the database refuses, a full batch does not make the writer try again before the second")]
    public async Task WhileTheDatabaseRefusesAFullBatchDoesNotMakeTheWriterTryAgainBeforeTheSecond()
    {
        Loop machine = new();
        machine.Lines.Refusing = true;

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Said(LogLineBuffer.BatchSize);
        await machine.Attempted(1, "the writer never tried the full batch");
        await machine.WaitingAgain("the writer never came back from the refusal");
        machine.Said(LogLineBuffer.BatchSize);
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        Assert.Equal(1, machine.Lines.Attempts);

        machine.Clock.Turn(Second);
        await machine.Attempted(2, "the writer never tried again after the second");
        await job.StopAsync(Cancel);
    }

    [Fact(DisplayName = "FR-001: past 10,000 lines held the oldest are dropped, and their count is written as one warning once the database takes lines again")]
    public async Task TheCountOfTheDroppedIsWrittenAsOneWarning()
    {
        Loop machine = new();
        machine.Lines.Refusing = true;

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.WaitingAgain("the writer never came back from the first refusal");
        LogLine[] lines = machine.Said(LogLineBuffer.Capacity + 50);
        await machine.Attempted(1, "the writer never tried");
        await machine.WaitingAgain("the writer never came back from the refusal");
        machine.Lines.Refusing = false;
        machine.Clock.Turn(Second);
        await machine.Written(LogLineBuffer.Capacity / LogLineBuffer.BatchSize, "the lines held were never written");
        await job.StopAsync(Cancel);

        IReadOnlyList<LogLine> written = [.. machine.Lines.Writes.SelectMany(batch => batch)];
        LogLine dropped = Assert.Single(written, line => line.Category == typeof(LogLineWriterJob).FullName);
        Assert.Equal(
            (LogSource.Api, LineLevel.Warning, $"50 {LogLineWriterJob.DroppedLines}", (IReadOnlyList<LogSubject>?)null),
            (dropped.Source, dropped.Level, dropped.Message, dropped.Subjects));
        Assert.Equal(lines[50..], written.Where(line => line != dropped));
        Assert.Contains(dropped, machine.Lines.Writes[0]);
    }

    [Theory(DisplayName = "FR-001: a batch the database refuses for what one line holds is written line by line, the refused line is let go and counted, and the lines behind it are written")]
    [InlineData("22021")]
    [InlineData("22P05")]
    [InlineData("23514")]
    public async Task ABatchRefusedForWhatOneLineHoldsDoesNotHoldBackTheLinesBehindIt(string sqlState)
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(5);
        Exception refusal = RefusedByTheServer(sqlState);
        machine.Lines.Refusal = writing => writing.Contains(lines[2]) ? refusal : null;

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Written(5, "the lines beside the refused one and the count of the lines let go were never written");
        await machine.WaitingAgain("the writer never came back from writing");
        await job.StopAsync(Cancel);

        Assert.Equal([lines[0], lines[1], lines[3], lines[4]], machine.Lines.Held.Take(4));
        Assert.Equal(5, machine.Lines.Held.Count);
        Assert.Equal(0, machine.Buffer.Count);

        HeardLine heard = Assert.Single(machine.Heard.Lines);
        Assert.Equal(
            (Microsoft.Extensions.Logging.LogLevel.Warning, "1 log line(s) were refused by the database and let go.", refusal),
            (heard.Level, heard.Text, heard.Thrown));
        Assert.Equal("1", heard.Only("Dropped"));

        LogLine noted = machine.Lines.Held[^1];
        Assert.Equal(
            (LogSource.Api, LineLevel.Warning, typeof(LogLineWriterJob).FullName, $"1 {LogLineWriterJob.RefusedLines}", (string?)null),
            (noted.Source, noted.Level, noted.Category, noted.Message, noted.Exception));
    }

    [Fact(DisplayName = "FR-001: lines the database refuses for what they hold are not written again and again, and their count is written after the second's wait")]
    public async Task LinesRefusedForWhatTheyHoldAreNotWrittenAgainAndAgain()
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(2);
        machine.Lines.Refusal = writing => writing.Any(lines.Contains) ? RefusedByTheServer("22021") : null;

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Attempted(3, "the lines were never tried one by one");
        await machine.WaitingAgain("the writer never came back from the refusal");

        Assert.Equal((3, 0), (machine.Lines.Attempts, machine.Lines.Held.Count));

        machine.Clock.Turn(Second);
        await machine.Written(1, "the count of the lines let go was never written");
        await machine.WaitingAgain("the writer never came back from writing the count");
        machine.Clock.Turn(Second);
        await machine.WaitingAgain("the writer never came back from a second with nothing held");
        await job.StopAsync(Cancel);

        Assert.Equal(4, machine.Lines.Attempts);
        Assert.Equal([$"2 {LogLineWriterJob.RefusedLines}"], machine.Lines.Held.Select(line => line.Message));
        Assert.Equal(["Warning 2 log line(s) were refused by the database and let go."], machine.Heard.Said);
    }

    [Fact(DisplayName = "FR-001: while the database refuses every line for what it holds, the writer's own count among them, the writer tries once a second and says so once")]
    public async Task WhileEveryLineIsRefusedTheWriterTriesOnceASecondAndSaysSoOnce()
    {
        Loop machine = new();
        machine.Said(3);
        Exception refusal = RefusedByTheServer("23502");
        machine.Lines.Refusal = _ => refusal;

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Attempted(4, "the lines were never tried one by one");
        await machine.WaitingAgain("the writer never came back from the first refusal");

        Assert.Equal((4, 0), (machine.Lines.Attempts, machine.Buffer.Count));

        machine.Clock.Turn(Second);
        await machine.Attempted(5, "the count was never tried after the second");
        await machine.WaitingAgain("the writer never came back from the second refusal");
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        Assert.Equal(5, machine.Lines.Attempts);

        machine.Clock.Turn(Second);
        await machine.Attempted(6, "the count was never tried after another second");
        await machine.WaitingAgain("the writer never came back from the third refusal");

        Assert.Equal((6, 0), (machine.Lines.Attempts, machine.Lines.Held.Count));

        HeardLine heard = Assert.Single(machine.Heard.Lines);
        Assert.Equal(
            (Microsoft.Extensions.Logging.LogLevel.Warning, "3 log line(s) were refused by the database and let go.", refusal),
            (heard.Level, heard.Text, heard.Thrown));

        await job.StopAsync(Cancel).WaitAsync(Eventually.Patience);
    }

    [Fact(DisplayName = "FR-001: while the database refuses every line for what it holds, a full batch does not make the writer try again before the second")]
    public async Task WhileEveryLineIsRefusedAFullBatchDoesNotMakeTheWriterTryAgainBeforeTheSecond()
    {
        Loop machine = new();
        machine.Said(LogLineBuffer.BatchSize * 2);
        machine.Lines.Refusal = _ => RefusedByTheServer("23505");

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.Attempted(LogLineBuffer.BatchSize + 1, "the first batch was never tried line by line");
        await machine.WaitingAgain("the writer never came back from the refusal");
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        Assert.Equal(
            (LogLineBuffer.BatchSize + 1, LogLineBuffer.BatchSize),
            (machine.Lines.Attempts, machine.Buffer.Count));

        await job.StopAsync(Cancel).WaitAsync(Eventually.Patience);
    }

    [Fact(DisplayName = "FR-001: the count of the lines let go while everything was refused is written with the next lines the database takes, and the total is said")]
    public async Task TheCountOfTheLinesLetGoIsWrittenWithTheNextLinesTheDatabaseTakes()
    {
        Loop machine = new();
        machine.Said(3);
        machine.Lines.Refusal = _ => RefusedByTheServer("23502");

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Attempted(4, "the lines were never tried one by one");
        await machine.WaitingAgain("the writer never came back from the first refusal");
        machine.Said(2);
        machine.Clock.Turn(Second);
        await machine.Attempted(7, "the lines said meanwhile were never tried one by one");
        await machine.WaitingAgain("the writer never came back from the second refusal");
        machine.Lines.Refusal = null;
        LogLine[] taken = machine.Said(1);
        machine.Clock.Turn(Second);
        await machine.Written(1, "the line the database takes was never written");
        await machine.WaitingAgain("the writer never came back from writing");
        await job.StopAsync(Cancel);

        IReadOnlyList<LogLine> written = Assert.Single(machine.Lines.Writes);
        Assert.Equal(taken[0], written[0]);
        Assert.Equal(
            (2, LineLevel.Warning, typeof(LogLineWriterJob).FullName, $"5 {LogLineWriterJob.RefusedLines}"),
            (written.Count, written[1].Level, written[1].Category, written[1].Message));
        Assert.Equal(
            [
                "Warning 3 log line(s) were refused by the database and let go.",
                "Warning 5 log line(s) were refused by the database and let go.",
            ],
            machine.Heard.Said);
        Assert.Null(machine.Heard.Lines[1].Thrown);
    }

    [Fact(DisplayName = "FR-001: when the application stops while the database refuses every line for what it holds, the last write ends")]
    public async Task WhenTheApplicationStopsWhileEveryLineIsRefusedTheLastWriteEnds()
    {
        Loop machine = new();
        machine.Lines.Refusal = _ => RefusedByTheServer("23502");

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Said(3);
        await job.StopAsync(Cancel).WaitAsync(Eventually.Patience);

        Assert.Equal((4, 0, 0), (machine.Lines.Attempts, machine.Buffer.Count, machine.Lines.Held.Count));
    }

    [Fact(DisplayName = "FR-001: when the database goes away while the lines are written one by one, the lines not yet written are held in their order and none is let go")]
    public async Task WhenTheDatabaseGoesAwayPartWayThroughTheRestIsHeld()
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(5);
        bool away = false;
        machine.Lines.Refusal = writing =>
        {
            if (away)
            {
                return new InvalidOperationException("The made-up store went away.");
            }

            if (writing.Count > 1)
            {
                return RefusedByTheServer("22021");
            }

            away = writing[0] == lines[1];

            return null;
        };

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Written(2, "the first lines were never written");
        await machine.WaitingAgain("the writer never came back from the outage");

        Assert.Equal(lines[..2], machine.Lines.Held);
        Assert.Equal(3, machine.Buffer.Count);
        Assert.Equal(
            ["Warning Log lines could not be written to the database; up to 10000 are held until it can be written again."],
            machine.Heard.Said);

        machine.Lines.Refusal = null;
        machine.Clock.Turn(Second);
        await machine.Written(3, "the lines held were never written");
        await job.StopAsync(Cancel);

        Assert.Equal(lines, machine.Lines.Held);
    }

    [Theory(DisplayName = "FR-001: a database that answers that it cannot serve now is the database being away, and every line is held")]
    [InlineData("57P03")]
    [InlineData("53300")]
    [InlineData("42P01")]
    [InlineData("08006")]
    public async Task ADatabaseThatCannotServeNowIsTheDatabaseBeingAway(string sqlState)
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(3);
        machine.Lines.Refusal = _ => RefusedByTheServer(sqlState);

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Attempted(1, "the writer never tried");
        await machine.WaitingAgain("the writer never came back from the refusal");

        Assert.Equal((1, 3), (machine.Lines.Attempts, machine.Buffer.Count));

        machine.Lines.Refusal = null;
        machine.Clock.Turn(Second);
        await machine.Written(1, "the lines held were never written");
        await job.StopAsync(Cancel);

        Assert.Equal(lines, machine.Lines.Held);
    }

    [Fact(DisplayName = "FR-001: a line said while the lines are being written, such as the SQL of the write, is not kept")]
    public async Task ALineSaidWhileTheLinesAreBeingWrittenIsNotKept()
    {
        Loop machine = new();
        machine.Said(2);

        using LogLineWriterJob job = machine.Job(new SayingLines(machine.Lines, machine.Provider().CreateLogger("Microsoft.EntityFrameworkCore.Database.Command")));
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Written(1, "the lines held were never written");
        await machine.WaitingAgain("the writer never came back from writing");
        machine.Clock.Turn(Second);
        await machine.WaitingAgain("the writer never came back from the second wait");
        await job.StopAsync(Cancel);

        Assert.Equal(0, machine.Buffer.Count);
        Assert.Single(machine.Lines.Writes);
    }

    [Fact(DisplayName = "FR-001: a line said beside the write, outside it, is kept")]
    public async Task ALineSaidBesideTheWriteIsKept()
    {
        Loop machine = new();
        machine.Said(1);

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await machine.Written(1, "the lines held were never written");
        machine.Provider().CreateLogger("Carina.Made.Up.Category").LogWarning("A made-up line beside the write.");
        await machine.WaitingAgain("the writer never came back from writing");
        machine.Clock.Turn(Second);
        await machine.Written(2, "the line said beside the write was never written");
        await job.StopAsync(Cancel);
    }

    [Fact(DisplayName = "FR-001: the lines held when the application stops are written before it stops")]
    public async Task TheLinesHeldWhenTheApplicationStopsAreWritten()
    {
        Loop machine = new();

        using LogLineWriterJob job = machine.Job();
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        LogLine[] lines = machine.Said(2);
        await job.StopAsync(Cancel);

        Assert.Equal(lines, Assert.Single(machine.Lines.Writes));
    }

    [Fact(DisplayName = "FR-001: asked to write what is held within a time, the writer writes it there and then and says it did, whether or not its loop is running")]
    public void AskedToWriteWithinATimeTheWriterWritesWhatIsHeld()
    {
        Loop machine = new();
        LogLine[] lines = machine.Said(LogLineBuffer.BatchSize + 3);

        using LogLineWriterJob job = machine.Job();

        Assert.True(job.WriteHeldWithin(Eventually.Patience));
        Assert.Equal(lines, machine.Lines.Held);
        Assert.Equal(0, machine.Buffer.Count);
    }

    [Fact(DisplayName = "FR-001: asked to write within a time while the database does not answer, the writer gives up when the time is over and does not throw")]
    public void AskedToWriteWithinATimeTheWriterGivesUpWhenTheDatabaseDoesNotAnswer()
    {
        Loop machine = new();
        machine.Said(3);
        TimeSpan allowed = TimeSpan.FromMilliseconds(300);
        long began = Environment.TickCount64;

        using LogLineWriterJob job = machine.Job(new UnansweringLogLines());

        Assert.False(job.WriteHeldWithin(allowed));
        Assert.InRange(Environment.TickCount64 - began, 0, (long)Eventually.Patience.TotalMilliseconds);
    }

    [Fact(DisplayName = "FR-001: asked to write within a time while the database is away, the writer says it did not, keeps the lines and does not throw")]
    public void AskedToWriteWithinATimeTheWriterKeepsTheLinesWhenTheDatabaseIsAway()
    {
        Loop machine = new();
        machine.Lines.Refusing = true;
        machine.Said(3);

        using LogLineWriterJob job = machine.Job();

        Assert.False(job.WriteHeldWithin(Eventually.Patience));
        Assert.Equal(3, machine.Buffer.Count);
    }

    [Fact(DisplayName = "FR-001: asked to write within a time while the loop is in the middle of a write, the writer waits its turn and no line is written twice")]
    public async Task AskedToWriteWhileTheLoopWritesTheWriterWaitsItsTurn()
    {
        Loop machine = new();
        LogLine[] first = machine.Said(2);
        OneAtATime store = new(machine.Lines);

        using LogLineWriterJob job = machine.Job(store);
        await job.StartAsync(Cancel);
        await machine.WaitingAgain("the writer never settled into its first wait");
        machine.Clock.Turn(Second);
        await Eventually.Happens(() => store.Entered is 1, "the loop never began its write");
        LogLine[] second = machine.Said(1);
        Task<bool> asked = Task.Run(() => job.WriteHeldWithin(Eventually.Patience));
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        Assert.False(asked.IsCompleted);

        store.Open.SetResult();

        Assert.True(await asked);
        Assert.Equal(1, store.MostAtOnce);
        Assert.Equal([.. first, .. second], machine.Lines.Held);

        await job.StopAsync(Cancel);
    }

    private static DbUpdateException RefusedByTheServer(string sqlState)
        => new(
            "The made-up store refused what it was handed.",
            new PostgresException("a made-up refusal", "ERROR", "ERROR", sqlState));

    private sealed class Loop
    {
        public HandTurnedClock Clock { get; } = new(Noon);

        public LogLineBuffer Buffer { get; } = new();

        public HeldLogLines Lines { get; } = new();

        public HeardOf<LogLineWriterJob> Heard { get; } = new();

        public LogLineLoggerProvider Provider() => new(Buffer, Clock);

        public LogLineWriterJob Job() => Job(Lines);

        public LogLineWriterJob Job(ILogLineRepository repository)
        {
            ServiceCollection services = new();
            services.AddScoped(_ => repository);

            return new LogLineWriterJob(
                services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
                Buffer,
                Clock,
                Heard);
        }

        public LogLine[] Said(int count)
        {
            LogLine[] lines = [.. Enumerable.Range(0, count).Select(index => LogLine.Write(
                Noon.UtcDateTime,
                LogSource.Api,
                LineLevel.Information,
                "Carina.Made.Up.Category",
                $"Made-up line {index}.",
                null,
                []))];

            foreach (LogLine line in lines)
            {
                Buffer.Hold(line);
            }

            return lines;
        }

        public Task WaitingAgain(string what) => Eventually.Happens(() => Clock.Pending is 1, what);

        public Task Written(int writes, string what) => Eventually.Happens(() => Lines.Writes.Count >= writes, what);

        public Task Attempted(int attempts, string what) => Eventually.Happens(() => Lines.Attempts >= attempts, what);
    }

    private sealed class OneAtATime(HeldLogLines held) : ILogLineRepository
    {
        private int inside;

        private int entered;

        private int mostAtOnce;

        public TaskCompletionSource Open { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Entered => Volatile.Read(ref entered);

        public int MostAtOnce => Volatile.Read(ref mostAtOnce);

        public async Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken)
        {
            int now = Interlocked.Increment(ref inside);

            if (now > Volatile.Read(ref mostAtOnce))
            {
                Volatile.Write(ref mostAtOnce, now);
            }

            Interlocked.Increment(ref entered);

            try
            {
                await Open.Task;
                await held.AddAsync(lines, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref inside);
            }
        }

        public Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken)
            => held.ForgetWrittenBeforeAsync(before, cancellationToken);

        public Task<IReadOnlyList<LogLine>> ListAsync(
            LogLineSelection selection,
            long? before,
            long? after,
            int take,
            CancellationToken cancellationToken)
            => held.ListAsync(selection, before, after, take, cancellationToken);

        public IAsyncEnumerable<LogLine> ReadOldestFirstAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.ReadOldestFirstAsync(selection, cancellationToken);

        public Task<LogLineMeasure> MeasureAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.MeasureAsync(selection, cancellationToken);

        public Task<IReadOnlyList<LogSubject>> SubjectsAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.SubjectsAsync(selection, cancellationToken);

        public Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
            => held.TallySinceAsync(since, cancellationToken);
    }

    private sealed class SayingLines(HeldLogLines held, ILogger saying) : ILogLineRepository
    {
        public async Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken)
        {
            saying.LogWarning("INSERT INTO made_up_table VALUES (1)");
            await Task.Yield();
            saying.LogError("INSERT INTO made_up_table VALUES (2)");
            await held.AddAsync(lines, cancellationToken);
        }

        public Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken)
            => held.ForgetWrittenBeforeAsync(before, cancellationToken);

        public Task<IReadOnlyList<LogLine>> ListAsync(
            LogLineSelection selection,
            long? before,
            long? after,
            int take,
            CancellationToken cancellationToken)
            => held.ListAsync(selection, before, after, take, cancellationToken);

        public IAsyncEnumerable<LogLine> ReadOldestFirstAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.ReadOldestFirstAsync(selection, cancellationToken);

        public Task<LogLineMeasure> MeasureAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.MeasureAsync(selection, cancellationToken);

        public Task<IReadOnlyList<LogSubject>> SubjectsAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.SubjectsAsync(selection, cancellationToken);

        public Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
            => held.TallySinceAsync(since, cancellationToken);
    }
}

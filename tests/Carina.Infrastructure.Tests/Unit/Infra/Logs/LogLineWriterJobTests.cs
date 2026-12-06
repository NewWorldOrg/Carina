using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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

        public Task<long> CountAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.CountAsync(selection, cancellationToken);

        public Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
            => held.TallySinceAsync(since, cancellationToken);
    }
}

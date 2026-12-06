using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineBufferTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "FR-001: lines are taken in the order they were held, a batch at a time")]
    public void LinesAreTakenInTheOrderTheyWereHeld()
    {
        LogLineBuffer buffer = new();
        LogLine[] lines = Lines(5);

        foreach (LogLine line in lines)
        {
            buffer.Hold(line);
        }

        Assert.Equal(lines[..3], buffer.Take(3));
        Assert.Equal(lines[3..], buffer.Take(3));
        Assert.Empty(buffer.Take(3));
    }

    [Fact(DisplayName = "FR-001: no more than 10,000 lines are held, and the oldest are dropped and counted")]
    public void NoMoreThanTenThousandLinesAreHeld()
    {
        LogLineBuffer buffer = new();
        LogLine[] lines = Lines(LogLineBuffer.Capacity + 3);

        foreach (LogLine line in lines)
        {
            buffer.Hold(line);
        }

        Assert.Equal((LogLineBuffer.Capacity, 3L), (buffer.Count, buffer.Dropped));
        Assert.Equal(lines[3], buffer.Take(1)[0]);
    }

    [Fact(DisplayName = "FR-001: lines put back go before the lines held since, and the count of the dropped comes back with them")]
    public void LinesPutBackGoBeforeTheLinesHeldSince()
    {
        LogLineBuffer buffer = new();
        LogLine[] lines = Lines(4);
        buffer.Hold(lines[0]);
        buffer.Hold(lines[1]);
        IReadOnlyList<LogLine> taken = buffer.Take(2);
        buffer.Hold(lines[2]);
        buffer.Hold(lines[3]);

        buffer.PutBack(taken, 7);

        Assert.Equal(lines, buffer.Take(10));
        Assert.Equal(7, buffer.TakeDropped());
        Assert.Equal(0, buffer.TakeDropped());
    }

    [Fact(DisplayName = "FR-001: lines put back past 10,000 drop the oldest of all")]
    public void LinesPutBackPastTheCapacityDropTheOldest()
    {
        LogLineBuffer buffer = new();
        LogLine[] lines = Lines(LogLineBuffer.Capacity + 2);
        buffer.Hold(lines[0]);
        buffer.Hold(lines[1]);
        IReadOnlyList<LogLine> taken = buffer.Take(2);

        foreach (LogLine line in lines[2..])
        {
            buffer.Hold(line);
        }

        buffer.PutBack(taken, 0);

        Assert.Equal((LogLineBuffer.Capacity, 2L), (buffer.Count, buffer.Dropped));
        Assert.Equal(lines[2], buffer.Take(1)[0]);
    }

    [Fact(DisplayName = "FR-001: the buffer says it is full once a batch of 200 is held")]
    public void TheBufferSaysItIsFullOnceABatchIsHeld()
    {
        LogLineBuffer buffer = new();
        LogLine[] lines = Lines(LogLineBuffer.BatchSize);
        Task filled = buffer.Filled;

        foreach (LogLine line in lines[..^1])
        {
            buffer.Hold(line);
        }

        Assert.False(filled.IsCompleted);

        buffer.Hold(lines[^1]);

        Assert.True(filled.IsCompleted);
        Assert.True(buffer.Filled.IsCompleted);

        buffer.Take(1);

        Assert.False(buffer.Filled.IsCompleted);
    }

    private static LogLine[] Lines(int count)
        => [.. Enumerable.Range(0, count).Select(index => LogLine.Write(
            Noon.AddMilliseconds(index),
            LogSource.Api,
            LogLevel.Information,
            "Made.Up.Category",
            $"Made-up line {index}.",
            null,
            []))];
}

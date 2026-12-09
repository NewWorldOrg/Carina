using Carina.Domain.Base;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;

using Puppis.Contracts;

namespace Carina.Domain.Logs;

public sealed class DriverLogDomainService(
    IDriverStatusReader status,
    IDriverClient driver,
    ILogSettingsRepository settings,
    ILogLineRepository lines,
    IAtomicWrite atomic)
{
    public const int Limit = 500;

    public const string MissedLines = "driver log line(s) were let go by the driver before they were read.";

    public async Task<DriverLogReading> ReadAsync(CancellationToken cancellationToken)
    {
        if (await OffersLogsAsync(cancellationToken) is not { } hello)
        {
            return DriverLogReading.Unreadable;
        }

        DriverLogPosition position = LogSettings.DriverPositionOver(await settings.ReadAsync(cancellationToken));

        return hello.Supports(DriverCapabilities.PreviousBootLogs)
            ? await ReadEveryBootAsync(position, cancellationToken)
            : await ReadWithoutNamingABootAsync(position, cancellationToken);
    }

    private async Task<DriverLogReading> ReadWithoutNamingABootAsync(
        DriverLogPosition position,
        CancellationToken cancellationToken)
    {
        int read = 0;

        while (true)
        {
            DriverCall<DriverLogsDto> asked = await AskAsync(position, cancellationToken);

            if (!asked.TryGetValue(out DriverLogsDto? answer))
            {
                return DriverLogReading.NotHandedOver(asked);
            }

            DriverLogPosition kept = await KeepAsync(position, position.ReadUpTo(answer.BootId), answer, cancellationToken);
            read += answer.Lines.Count;

            if (answer.Lines.Count < Limit || kept == position)
            {
                return DriverLogReading.Read(read);
            }

            position = kept;
        }
    }

    private async Task<DriverLogReading> ReadEveryBootAsync(
        DriverLogPosition start,
        CancellationToken cancellationToken)
    {
        DriverCall<DriverLogsDto> boots = await driver.GetLogsAsync(0, 1, cancellationToken);

        if (!boots.TryGetValue(out DriverLogsDto? held))
        {
            return DriverLogReading.NotHandedOver(boots);
        }

        BootReading reading = new(start, 0, null);

        foreach (string earlier in held.PreviousBoots)
        {
            reading = await ReadBootAsync(earlier, start, reading, toItsEnd: true, cancellationToken);

            if (reading.Failed is not null)
            {
                return reading.Failed;
            }
        }

        reading = await ReadBootAsync(held.BootId, start, reading, toItsEnd: false, cancellationToken);

        return reading.Failed ?? DriverLogReading.Read(reading.Read);
    }

    private async Task<BootReading> ReadBootAsync(
        string bootId,
        DriverLogPosition start,
        BootReading reading,
        bool toItsEnd,
        CancellationToken cancellationToken)
    {
        DriverLogPosition position = reading.Kept;
        long from = start.ReadUpTo(bootId);
        int read = reading.Read;

        while (true)
        {
            DriverCall<DriverLogsDto> asked = await driver.GetBootLogsAsync(bootId, from, Limit, cancellationToken);

            if (!asked.TryGetValue(out DriverLogsDto? answer))
            {
                return new BootReading(position, read, DriverLogReading.NotHandedOver(asked));
            }

            DriverLogsDto named = answer with { BootId = bootId };
            DriverLogPosition kept = await KeepAsync(position, from, named, cancellationToken);
            read += named.Lines.Count;

            if (Finished(named, kept, position, toItsEnd))
            {
                return new BootReading(kept, read, null);
            }

            position = kept;
            from = kept.Seq;
        }
    }

    public static LogLevel LevelOf(DriverLogLevel level)
        => level switch
        {
            DriverLogLevel.Warning => LogLevel.Warning,
            DriverLogLevel.Error => LogLevel.Error,
            DriverLogLevel.Critical => LogLevel.Critical,
            _ => LogLevel.Information,
        };

    private static bool Finished(DriverLogsDto answer, DriverLogPosition kept, DriverLogPosition position, bool toItsEnd)
    {
        if (answer.Lines.Count is 0 || kept == position)
        {
            return true;
        }

        return !toItsEnd && answer.Lines.Count < Limit;
    }

    private async Task<DriverHello?> OffersLogsAsync(CancellationToken cancellationToken)
    {
        DriverObservation observation = await status.ReadAsync(cancellationToken);

        if (observation.Connection is DriverConnection.NotConnected)
        {
            return null;
        }

        return observation.Hello is { } hello && hello.Supports(DriverCapabilities.Logs) ? hello : null;
    }

    private async Task<DriverCall<DriverLogsDto>> AskAsync(DriverLogPosition position, CancellationToken cancellationToken)
    {
        DriverCall<DriverLogsDto> asked = await driver.GetLogsAsync(position.Seq, Limit, cancellationToken);

        if (!asked.TryGetValue(out DriverLogsDto? answer))
        {
            return asked;
        }

        return position.Seq is 0 || position.ReadUpTo(answer.BootId) is not 0
            ? asked
            : await driver.GetLogsAsync(0, Limit, cancellationToken);
    }

    private async Task<DriverLogPosition> KeepAsync(
        DriverLogPosition position,
        long from,
        DriverLogsDto answer,
        CancellationToken cancellationToken)
    {
        DriverLogPosition next = position.After(answer, from);
        IReadOnlyList<LogLine> written = Written(position.MissedBefore(answer, from), answer.Lines);

        if (written.Count is 0 && next == position)
        {
            return position;
        }

        await atomic.AllOrNothingAsync(
            async token =>
            {
                await lines.AddAsync(written, token);
                await settings.SaveDriverPositionAsync(next, token);

                return next;
            },
            cancellationToken);

        return next;
    }

    private static IReadOnlyList<LogLine> Written(long missed, IReadOnlyList<DriverLogLineDto> read)
    {
        IEnumerable<LogLine> lines = read.Select(Line);

        return missed > 0 && read is [DriverLogLineDto first, ..]
            ? [Missed(missed, first.At.UtcDateTime), .. lines]
            : [.. lines];
    }

    private static LogLine Line(DriverLogLineDto line)
        => LogLine.Write(
            line.At.UtcDateTime,
            LogSource.Driver,
            LevelOf(line.Level),
            line.Category,
            line.Message,
            line.Exception,
            []);

    private static LogLine Missed(long missed, DateTime at)
        => LogLine.Write(
            at,
            LogSource.Api,
            LogLevel.Warning,
            typeof(DriverLogDomainService).FullName!,
            $"{missed} {MissedLines}",
            null,
            []);

    private sealed record BootReading(DriverLogPosition Kept, int Read, DriverLogReading? Failed);
}

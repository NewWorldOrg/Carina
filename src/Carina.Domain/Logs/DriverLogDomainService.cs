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

    public const int MostLinesARound = 10 * Limit;

    public const string MissedLines = "driver log line(s) were let go by the driver before they were read.";

    public async Task<DriverLogReading> ReadAsync(CancellationToken cancellationToken)
    {
        if (await OffersLogsAsync(cancellationToken) is not { } hello)
        {
            return DriverLogReading.Unreadable;
        }

        LogSettings? held = await settings.ReadAsync(cancellationToken);

        return hello.Supports(DriverCapabilities.PreviousBootLogs)
            ? await ReadEveryBootAsync(held, cancellationToken)
            : await ReadWithoutNamingABootAsync(LogSettings.DriverPositionOver(held), cancellationToken);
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

            DriverLogPosition kept = await KeepAsync(position, answer, cancellationToken);
            read += answer.Lines.Count;

            if (answer.Lines.Count < Limit || kept == position)
            {
                return DriverLogReading.Read(read);
            }

            position = kept;
        }
    }

    private async Task<DriverLogReading> ReadEveryBootAsync(LogSettings? held, CancellationToken cancellationToken)
    {
        DriverCall<DriverLogsDto> boots = await driver.GetLogsAsync(0, 1, cancellationToken);

        if (!boots.TryGetValue(out DriverLogsDto? listed))
        {
            return DriverLogReading.NotHandedOver(boots);
        }

        BootsRead reading = new(
            LogSettings.DriverPositionOver(held),
            LogSettings.DriverEarlierPositionOver(held),
            0,
            null);

        reading = await ReadEarlierBootsAsync(listed.PreviousBoots, reading, cancellationToken);

        if (reading.Read >= MostLinesARound)
        {
            return DriverLogReading.Read(reading.Read);
        }

        DriverLogReading? earlierFailed = reading.Stopped;
        reading = await ReadBootAsync(listed.BootId, BootOfTheDriver.Current, reading with { Stopped = null }, cancellationToken);

        return earlierFailed ?? reading.Stopped ?? DriverLogReading.Read(reading.Read);
    }

    private async Task<BootsRead> ReadEarlierBootsAsync(
        IReadOnlyList<string> earlierBoots,
        BootsRead reading,
        CancellationToken cancellationToken)
    {
        foreach (string earlier in earlierBoots)
        {
            reading = await ReadBootAsync(earlier, BootOfTheDriver.Earlier, reading, cancellationToken);

            if (reading.Stopped is not null)
            {
                return reading;
            }
        }

        return reading;
    }

    private async Task<BootsRead> ReadBootAsync(
        string bootId,
        BootOfTheDriver boot,
        BootsRead reading,
        CancellationToken cancellationToken)
    {
        long from = reading.ReadUpTo(bootId);

        while (reading.Read < MostLinesARound)
        {
            DriverCall<DriverLogsDto> asked = await driver.GetBootLogsAsync(bootId, from, Limit, cancellationToken);

            if (!asked.TryGetValue(out DriverLogsDto? answer))
            {
                return reading with { Stopped = DriverLogReading.NotHandedOver(asked) };
            }

            if (answer.Lines is not [.., DriverLogLineDto last] || last.Seq <= from)
            {
                return reading;
            }

            DriverLogPosition next = new(bootId, last.Seq);
            IReadOnlyList<LogLine> written = Written(reading.MissedBefore(answer.Lines[0], from), answer.Lines);
            await KeepBootAsync(written, next, boot, cancellationToken);
            reading = reading.Kept(next, boot, answer.Lines.Count);
            from = last.Seq;

            if (boot is BootOfTheDriver.Current && answer.Lines.Count < Limit)
            {
                return reading;
            }
        }

        return reading with { Stopped = DriverLogReading.Read(reading.Read) };
    }

    private async Task KeepBootAsync(
        IReadOnlyList<LogLine> written,
        DriverLogPosition next,
        BootOfTheDriver boot,
        CancellationToken cancellationToken)
        => await atomic.AllOrNothingAsync(
            async token =>
            {
                await lines.AddAsync(written, token);
                await SavePositionAsync(next, boot, token);

                return next;
            },
            cancellationToken);

    private Task SavePositionAsync(DriverLogPosition next, BootOfTheDriver boot, CancellationToken cancellationToken)
        => boot is BootOfTheDriver.Current
            ? settings.SaveDriverPositionAsync(next, cancellationToken)
            : settings.SaveDriverEarlierPositionAsync(next, cancellationToken);

    public static LogLevel LevelOf(DriverLogLevel level)
        => level switch
        {
            DriverLogLevel.Warning => LogLevel.Warning,
            DriverLogLevel.Error => LogLevel.Error,
            DriverLogLevel.Critical => LogLevel.Critical,
            _ => LogLevel.Information,
        };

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
        DriverLogsDto answer,
        CancellationToken cancellationToken)
    {
        DriverLogPosition next = position.After(answer);
        IReadOnlyList<LogLine> written = Written(position.MissedBefore(answer), answer.Lines);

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

    private enum BootOfTheDriver
    {
        Earlier,
        Current,
    }

    private sealed record BootsRead(DriverLogPosition Current, DriverLogPosition Earlier, int Read, DriverLogReading? Stopped)
    {
        public long ReadUpTo(string bootId) => Math.Max(Current.ReadUpTo(bootId), Earlier.ReadUpTo(bootId));

        public long MissedBefore(DriverLogLineDto first, long from)
            => Current.BootId is null && Earlier.BootId is null ? 0 : Math.Max(0, first.Seq - from - 1);

        public BootsRead Kept(DriverLogPosition next, BootOfTheDriver boot, int lines)
            => boot is BootOfTheDriver.Current
                ? this with { Current = next, Read = Read + lines }
                : this with { Earlier = next, Read = Read + lines };
    }
}

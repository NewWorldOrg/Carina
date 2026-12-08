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
        if (!await OffersLogsAsync(cancellationToken))
        {
            return DriverLogReading.Unreadable;
        }

        DriverLogPosition position = LogSettings.DriverPositionOver(await settings.ReadAsync(cancellationToken));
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

    public static LogLevel LevelOf(DriverLogLevel level)
        => level switch
        {
            DriverLogLevel.Warning => LogLevel.Warning,
            DriverLogLevel.Error => LogLevel.Error,
            DriverLogLevel.Critical => LogLevel.Critical,
            _ => LogLevel.Information,
        };

    private async Task<bool> OffersLogsAsync(CancellationToken cancellationToken)
    {
        DriverObservation observation = await status.ReadAsync(cancellationToken);

        return observation.Connection is not DriverConnection.NotConnected
            && observation.Hello?.Supports(DriverCapabilities.Logs) is true;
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
}

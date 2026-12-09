using Puppis.Contracts;

namespace Carina.Domain.Logs;

public sealed record DriverLogPosition(string? BootId, long Seq)
{
    public static DriverLogPosition Start { get; } = new(null, 0);

    public long ReadUpTo(string bootId) => string.Equals(bootId, BootId, StringComparison.Ordinal) ? Seq : 0;

    public long MissedBefore(DriverLogsDto answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return MissedBefore(answer, ReadUpTo(answer.BootId));
    }

    public long MissedBefore(DriverLogsDto answer, long from)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return BootId is not null && answer.Lines is [DriverLogLineDto first, ..]
            ? Math.Max(0, first.Seq - from - 1)
            : 0;
    }

    public DriverLogPosition After(DriverLogsDto answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return After(answer, ReadUpTo(answer.BootId));
    }

    public DriverLogPosition After(DriverLogsDto answer, long from)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return new DriverLogPosition(
            answer.BootId,
            answer.Lines is [.., DriverLogLineDto last] ? last.Seq : from);
    }
}

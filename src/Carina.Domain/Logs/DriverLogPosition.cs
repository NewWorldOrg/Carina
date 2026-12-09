using Puppis.Contracts;

namespace Carina.Domain.Logs;

public sealed record DriverLogPosition(string? BootId, long Seq)
{
    public static DriverLogPosition Start { get; } = new(null, 0);

    public long ReadUpTo(string bootId) => string.Equals(bootId, BootId, StringComparison.Ordinal) ? Seq : 0;

    public long MissedBefore(DriverLogsDto answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return BootId is not null && answer.Lines is [DriverLogLineDto first, ..]
            ? Math.Max(0, first.Seq - ReadUpTo(answer.BootId) - 1)
            : 0;
    }

    public DriverLogPosition After(DriverLogsDto answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return new DriverLogPosition(
            answer.BootId,
            answer.Lines is [.., DriverLogLineDto last] ? last.Seq : ReadUpTo(answer.BootId));
    }
}

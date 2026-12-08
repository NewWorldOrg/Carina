using Carina.Domain.Driver;

namespace Carina.Domain.Logs;

public sealed record DriverLogReading(bool Readable, int Lines)
{
    public static DriverLogReading Unreadable { get; } = new(false, 0);

    public DriverCallOutcome? NotHandedOverAs { get; private init; }

    public string? Reason { get; private init; }

    public Exception? Cause { get; private init; }

    public static DriverLogReading Read(int lines) => new(true, lines);

    public static DriverLogReading NotHandedOver<T>(DriverCall<T> asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        return new DriverLogReading(false, 0)
        {
            NotHandedOverAs = asked.Outcome,
            Reason = asked.Problem?.Title ?? asked.Failure,
            Cause = asked.Cause,
        };
    }
}

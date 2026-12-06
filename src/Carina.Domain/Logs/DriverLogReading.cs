namespace Carina.Domain.Logs;

public sealed record DriverLogReading(bool Readable, int Lines)
{
    public static DriverLogReading Unreadable { get; } = new(false, 0);

    public static DriverLogReading Read(int lines) => new(true, lines);
}

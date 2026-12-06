using Carina.Domain.Logs;

namespace Carina.Infrastructure.Logs;

public sealed class DriverLogReadability
{
    private volatile bool readable;

    public bool Readable => readable;

    public void Record(DriverLogReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        readable = reading.Readable;
    }
}

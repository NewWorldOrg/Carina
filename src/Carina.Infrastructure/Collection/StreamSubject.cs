using Carina.Domain.Channels;

namespace Carina.Infrastructure.Collection;

public static class StreamSubject
{
    public static Guid Of(NetworkId network, TransportStreamId stream)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(stream);

        return new Guid(
            network.Value,
            unchecked((short)(stream.Value >> 16)),
            unchecked((short)stream.Value),
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0);
    }
}

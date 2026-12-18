using Carina.Domain.Encodings;
using Carina.Domain.Machines;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeSetGroundReader(IMachineCapabilityReader machine, MachineSettings programmes, EncodePlaces places)
{
    public async Task<EncodeSetGround> ReadAsync(CancellationToken cancellationToken)
        => new(await machine.ReadAsync(cancellationToken), programmes.Card, places.Held);
}

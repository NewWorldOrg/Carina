using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Migration;
using Carina.Domain.Recordings;

namespace Carina.TestSupport;

public sealed class HeldMigrationEncodeSet(EncodeSetDomainService sets) : IMigrationEncodeSet
{
    public IReadOnlyList<OutputRoot> Held { get; set; } = [new OutputRoot("encodes"), new OutputRoot("elsewhere")];

    private EncodeSetGround Ground
        => new(
            MachineCapabilities.Of(CardStanding.NodeMissing, [Faculty.EncodeH264OnTheProcessor], string.Empty),
            CardKind.Vaapi,
            Held);

    public async Task<EncodeUnaskedStanding> StandingAsync(CancellationToken cancellationToken)
        => (await sets.ReadAsync(Ground, cancellationToken)).WhereArtefactsGo;

    public async Task<EncodeSetRows?> AgreeAsync(DateTime at, CancellationToken cancellationToken)
        => (await sets.AgreeAsync(Ground, at, cancellationToken))?.Rows;
}

using Carina.Domain.Encodings;
using Carina.Domain.Migration;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Migration;

public sealed class MigrationEncodeSet(EncodeSetDomainService sets, EncodeSetGroundReader ground) : IMigrationEncodeSet
{
    public async Task<EncodeUnaskedStanding> StandingAsync(CancellationToken cancellationToken)
        => (await sets.ReadAsync(await ground.ReadAsync(cancellationToken), cancellationToken)).WhereArtefactsGo;

    public async Task<EncodeSetRows?> AgreeAsync(DateTime at, CancellationToken cancellationToken)
        => (await sets.AgreeAsync(await ground.ReadAsync(cancellationToken), at, cancellationToken))?.Rows;
}

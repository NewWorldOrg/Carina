using Carina.Domain.Encodings;

namespace Carina.Domain.Migration;

public interface IMigrationEncodeSet
{
    Task<EncodeUnaskedStanding> StandingAsync(CancellationToken cancellationToken);

    Task<EncodeSetRows?> AgreeAsync(DateTime at, CancellationToken cancellationToken);
}

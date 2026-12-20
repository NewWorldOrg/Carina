using Carina.Domain.Encodings;
using Carina.Domain.Machines;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeSetGroundReader(
    IMachineCapabilityReader machine,
    MachineSettings programmes,
    EncodePlaces places,
    EncodeSettings? deployed = null,
    IQualityProgramme? programme = null)
{
    public async Task<EncodeSetGround> ReadAsync(CancellationToken cancellationToken)
        => new(await machine.ReadAsync(cancellationToken), programmes.Card, places.Held)
        {
            Prefer = deployed?.Prefer ?? EncodeEncoder.Software,
            FfmpegVersion = programme is null ? EncodeQualityCase.VersionUnread : await programme.VersionAsync(cancellationToken),
            Revision = FfmpegQualityInvocation.Revision,
        };
}

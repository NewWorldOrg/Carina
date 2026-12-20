namespace Carina.Domain.Encodings;

public sealed class EncodeFallingBehindDomainService(
    IEncodePaceReader pace,
    IEncodeProfileRepository profiles,
    IEncodeDestinationRepository destinations,
    TimeProvider clock)
{
    public async Task<EncodeFallingBehind?> JudgeAsync(
        EncodeQualityStanding quality,
        int coresARunTakes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(quality);

        EncodeSetPointer pointed = EncodeSets.Pointed(
            await destinations.ListAsync(cancellationToken),
            await profiles.ListAsync(cancellationToken));
        EncodePace paced = await pace.ReadAsync(
            EncodeFallingBehinds.FinishedSince(clock.GetUtcNow().UtcDateTime),
            pointed.Profile?.Id,
            cancellationToken);

        return EncodeFallingBehinds.Of(EncodeFallingBehinds.Speed(quality), coresARunTakes, paced);
    }
}

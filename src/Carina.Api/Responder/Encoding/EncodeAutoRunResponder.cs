using Carina.Api.Services;
using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

namespace Carina.Api.Responder.Encoding;

public sealed record EncodeEncoderChoiceResponder(EncodeEncoderChoice Encoder, IReadOnlyList<EncodeCodec> Codecs);

public sealed record EncodeChoicesResponder(
    IReadOnlyList<EncodeCodec> Codecs,
    IReadOnlyList<EncodeEncoderChoiceResponder> Encoders,
    IReadOnlyList<string> OutputRoots)
{
    public static EncodeChoicesResponder Of(EncodeSetOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);

        return new EncodeChoicesResponder(
            offer.Codecs,
            [.. offer.Encoders.Select(each => new EncodeEncoderChoiceResponder(each.Encoder, each.Codecs))],
            [.. offer.OutputRoots.Select(root => root.Value)]);
    }
}

public sealed record EncodeQualityResponder(
    EncodeQualityState State,
    DateTime? MeasuredAt,
    IReadOnlyList<double> Deltas,
    double? SizeRatio,
    double? SecondsPerMinute,
    EncodeQualityReason? Reason)
{
    public static EncodeQualityResponder Of(EncodeQualityStanding standing)
    {
        ArgumentNullException.ThrowIfNull(standing);

        EncodeQualityMeasurement? settled = standing.Settled;

        return new EncodeQualityResponder(
            standing.State,
            settled?.MeasuredAt,
            settled?.Deltas ?? [],
            settled?.SizeRatio,
            settled?.SecondsPerMinute,
            standing.Reason);
    }
}

public sealed record EncodeFallingBehindResponder(EncodeFallingBehindReason Reason, double? BacklogHours)
{
    public static EncodeFallingBehindResponder? Of(EncodeFallingBehind? behind)
        => behind is null ? null : new EncodeFallingBehindResponder(behind.Reason, behind.BacklogHours);
}

public sealed record EncodeAutoRunResponder(
    bool Automatically,
    int MostCores,
    int CoresThisMachineHas,
    IReadOnlyList<RecordingOutcome> Subject,
    bool Stored,
    DateTime? UpdatedAt,
    EncodeUnaskedStanding WhereArtefactsGo,
    EncodeCodec Codec,
    EncodeEncoderChoice Encoder,
    EncodeResolution Resolution,
    Deinterlace Deinterlace,
    string? OutputRoot,
    int RateFactor,
    int Quantiser,
    EncodeChoicesResponder Choices,
    EncodeEncoder? ResolvedEncoder,
    EncodeQualityResponder Quality,
    EncodeFallingBehindResponder? FallingBehind)
{
    public static EncodeAutoRunResponder Of(EncodeAutoRunReading reading, int coresThisMachineHas)
    {
        ArgumentNullException.ThrowIfNull(reading);

        EncodeAutoRunStanding standing = reading.Standing;
        EncodeSet set = reading.Set.Set;

        return new EncodeAutoRunResponder(
            standing.Automatically,
            standing.MostCores,
            coresThisMachineHas,
            EncodeAutoRun.Subject,
            standing.Stored,
            standing.UpdatedAt,
            reading.WhereArtefactsGo,
            set.Codec,
            set.Encoder,
            set.Resolution,
            set.Deinterlace,
            set.OutputRoot?.Value,
            reading.Set.Rate.RateFactor.RateFactor,
            reading.Set.Rate.Quantiser.Quantiser,
            EncodeChoicesResponder.Of(reading.Set.Offer),
            reading.ResolvedEncoder,
            EncodeQualityResponder.Of(reading.Quality),
            EncodeFallingBehindResponder.Of(reading.FallingBehind));
    }
}

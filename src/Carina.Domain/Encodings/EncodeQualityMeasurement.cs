using Carina.Domain.Base;

namespace Carina.Domain.Encodings;

public enum EncodeQualityOutcome
{
    Asked = 1,

    Measured = 2,

    Failed = 3,

    NoSample = 4,
}

public sealed class EncodeQualityMeasurement
{
    public const int LongestReason = 500;

    private EncodeQualityMeasurement()
    {
    }

    public EncodeQualityMeasurementId Id { get; private set; } = null!;

    public DateTime MeasuredAt { get; private set; }

    public string FfmpegVersion { get; private set; } = null!;

    public EncodeEncoder Encoder { get; private set; }

    public EncodeCodec Codec { get; private set; }

    public EncodeResolution Resolution { get; private set; }

    public Deinterlace Deinterlace { get; private set; }

    public EncodeQualityOutcome Outcome { get; private set; }

    public string? Reason { get; private set; }

    public int? Quantiser { get; private set; }

    public double? FirstDelta { get; private set; }

    public double? SecondDelta { get; private set; }

    public double? SizeRatio { get; private set; }

    public double? SecondsPerMinute { get; private set; }

    public EncodeQualityCase Case => new(FfmpegVersion, Encoder, Codec, Resolution, Deinterlace);

    public IReadOnlyList<double> Deltas
        => FirstDelta is { } first && SecondDelta is { } second ? [first, second] : [];

    public static EncodeQualityMeasurement Asked(EncodeQualityCase measured, DateTime at)
        => Made(measured, at, EncodeQualityOutcome.Asked, null, null);

    public static EncodeQualityMeasurement NoSample(EncodeQualityCase measured, DateTime at)
        => Made(measured, at, EncodeQualityOutcome.NoSample, null, null);

    public static EncodeQualityMeasurement Failed(EncodeQualityCase measured, DateTime at, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return Made(measured, at, EncodeQualityOutcome.Failed, ProgrammeNote.Of(reason, LongestReason), null);
    }

    public static EncodeQualityMeasurement Measured(EncodeQualityCase measured, DateTime at, EncodeQualitySearch search)
    {
        ArgumentNullException.ThrowIfNull(search);

        if (search.Chosen is not { } chosen)
        {
            throw new ArgumentException("A measurement is written once the search has nothing left to try.", nameof(search));
        }

        return Made(
            measured,
            at,
            EncodeQualityOutcome.Measured,
            search.ReachedTheBaseline ? null : BelowTheBaseline,
            chosen);
    }

    public const string BelowTheBaseline = "even the finest value tried stays below the baseline";

    public static EncodeQualityMeasurement Rehydrate(
        EncodeQualityMeasurementId id,
        DateTime measuredAt,
        EncodeQualityCase measured,
        EncodeQualityOutcome outcome,
        string? reason,
        EncodeQualityTrial? chosen)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(measured);

        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A measurement ends in one of the ways named here.");
        }

        if ((outcome is EncodeQualityOutcome.Measured) != (chosen is not null))
        {
            throw new ArgumentException("A measurement that chose a value says which, and no other names one.", nameof(chosen));
        }

        if (outcome is EncodeQualityOutcome.Failed && string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("A measurement that failed says why.", nameof(reason));
        }

        if (reason is { Length: > LongestReason })
        {
            throw new ArgumentException($"A reason is at most {LongestReason} characters.", nameof(reason));
        }

        return new EncodeQualityMeasurement
        {
            Id = id,
            MeasuredAt = UtcTimes.Required(measuredAt, nameof(measuredAt)),
            FfmpegVersion = measured.FfmpegVersion,
            Encoder = measured.Encoder,
            Codec = measured.Codec,
            Resolution = measured.Resolution,
            Deinterlace = measured.Deinterlace,
            Outcome = outcome,
            Reason = reason,
            Quantiser = chosen?.Quantiser,
            FirstDelta = chosen?.Deltas[0],
            SecondDelta = chosen?.Deltas[1],
            SizeRatio = chosen?.SizeRatio,
            SecondsPerMinute = chosen?.SecondsPerMinute,
        };
    }

    private static EncodeQualityMeasurement Made(
        EncodeQualityCase measured,
        DateTime at,
        EncodeQualityOutcome outcome,
        string? reason,
        EncodeQualityTrial? chosen)
        => Rehydrate(EncodeQualityMeasurementId.New(), at, measured, outcome, reason, chosen);
}

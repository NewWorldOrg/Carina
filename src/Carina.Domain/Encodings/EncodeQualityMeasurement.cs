using Carina.Domain.Base;

namespace Carina.Domain.Encodings;

public enum EncodeQualityOutcome
{
    Asked = 1,

    Measured = 2,

    Failed = 3,

    NoSample = 4,
}

public enum EncodeQualityReason
{
    ProgrammeVersionUnread = 1,

    OutputRootNotHeld = 2,

    BelowTheBaseline = 3,

    ProgrammeFailed = 4,

    NothingMade = 5,

    NoReading = 6,

    NoWorkPlace = 7,
}

public static class EncodeQualityReasons
{
    public static readonly IReadOnlyList<EncodeQualityReason> OfAFailure =
    [
        EncodeQualityReason.ProgrammeFailed,
        EncodeQualityReason.NothingMade,
        EncodeQualityReason.NoReading,
        EncodeQualityReason.NoWorkPlace,
    ];

    public static bool Fits(EncodeQualityOutcome outcome, EncodeQualityReason? reason)
        => outcome switch
        {
            EncodeQualityOutcome.Failed => reason is { } why && OfAFailure.Contains(why),
            EncodeQualityOutcome.Measured => reason is null or EncodeQualityReason.BelowTheBaseline,
            _ => reason is null,
        };
}

public sealed class EncodeQualityMeasurement
{

    private EncodeQualityMeasurement()
    {
    }

    public EncodeQualityMeasurementId Id { get; private set; } = null!;

    public DateTime MeasuredAt { get; private set; }

    public string FfmpegVersion { get; private set; } = null!;

    public int Revision { get; private set; }

    public EncodeEncoder Encoder { get; private set; }

    public EncodeCodec Codec { get; private set; }

    public EncodeResolution Resolution { get; private set; }

    public Deinterlace Deinterlace { get; private set; }

    public EncodeQualityOutcome Outcome { get; private set; }

    public EncodeQualityReason? Reason { get; private set; }

    public int? Quantiser { get; private set; }

    public double? FirstDelta { get; private set; }

    public double? SecondDelta { get; private set; }

    public double? SizeRatio { get; private set; }

    public double? SecondsPerMinute { get; private set; }

    public int? Cores { get; private set; }

    public EncodeQualityCase Case => new(FfmpegVersion, Encoder, Codec, Resolution, Deinterlace) { Revision = Revision };

    public IReadOnlyList<double> Deltas
        => FirstDelta is { } first && SecondDelta is { } second ? [first, second] : [];

    public static EncodeQualityMeasurement Asked(EncodeQualityCase measured, DateTime at)
        => Made(measured, at, EncodeQualityOutcome.Asked, null, null);

    public static EncodeQualityMeasurement NoSample(EncodeQualityCase measured, DateTime at)
        => Made(measured, at, EncodeQualityOutcome.NoSample, null, null);

    public static EncodeQualityMeasurement Failed(EncodeQualityCase measured, DateTime at, EncodeQualityReason reason)
        => Made(measured, at, EncodeQualityOutcome.Failed, reason, null);

    public static EncodeQualityMeasurement Measured(EncodeQualityCase measured, DateTime at, EncodeQualitySearch search, int? cores = null)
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
            search.ReachedTheBaseline ? null : EncodeQualityReason.BelowTheBaseline,
            chosen,
            cores);
    }

    public static EncodeQualityMeasurement Rehydrate(
        EncodeQualityMeasurementId id,
        DateTime measuredAt,
        EncodeQualityCase measured,
        EncodeQualityOutcome outcome,
        EncodeQualityReason? reason,
        EncodeQualityTrial? chosen,
        int? cores = null)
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

        if (cores is { } ranOn)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(ranOn, 1, nameof(cores));
        }

        if (cores is not null && chosen is null)
        {
            throw new ArgumentException("Only a measurement that chose a value ran trials on cores.", nameof(cores));
        }

        if (!EncodeQualityReasons.Fits(outcome, reason))
        {
            throw new ArgumentException(
                "A measurement that failed says why in one of the words a failure has, one that chose a value says at most that it stayed below the baseline, and no other gives a reason.",
                nameof(reason));
        }

        return new EncodeQualityMeasurement
        {
            Id = id,
            MeasuredAt = UtcTimes.Required(measuredAt, nameof(measuredAt)),
            FfmpegVersion = measured.FfmpegVersion,
            Revision = measured.Revision,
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
            Cores = cores,
        };
    }

    private static EncodeQualityMeasurement Made(
        EncodeQualityCase measured,
        DateTime at,
        EncodeQualityOutcome outcome,
        EncodeQualityReason? reason,
        EncodeQualityTrial? chosen,
        int? cores = null)
        => Rehydrate(EncodeQualityMeasurementId.New(), at, measured, outcome, reason, chosen, cores);
}

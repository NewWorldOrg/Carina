using Carina.Domain.Encodings;

namespace Carina.Api.Services;

public enum EncodingFailure
{
    Refused = 1,

    DriverUnreachable = 2,

    DriverRefused = 3,

    NoSuchProfile = 4,

    NoSuchDestination = 5,

    NoSuchRecording = 6,

    NoSuchJob = 7,

    RecordingStillBeingWritten = 8,

    RecordingFailed = 9,

    AlreadyInTheQueue = 10,

    AlreadyEncoded = 11,

    AlreadyOver = 12,

    MovedMeanwhile = 13,

    StillInFlight = 14,

    AlreadyRetired = 15,

    StillTheDefault = 16,

    TheLastOne = 17,

    NowhereToPutAnArtefact = 18,
}

public static class EncodeRefusals
{
    public static string Describe(IReadOnlyList<EncodeRefusal> refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);

        return string.Join(" ", refusals.Select(Describe));
    }

    public static string Describe(EncodeRefusal refusal) => refusal switch
    {
        EncodeRefusal.CodecUnknown => $"codec: one of {string.Join(", ", Enum.GetNames<EncodeCodec>())}.",
        EncodeRefusal.ResolutionUnknown => $"resolution: one of {string.Join(", ", Enum.GetNames<EncodeResolution>())}.",
        EncodeRefusal.DeinterlaceUnknown => $"deinterlace: one of {string.Join(", ", Enum.GetNames<Deinterlace>())}.",
        EncodeRefusal.RateFactorOutOfRange =>
            $"rateFactor: a constant rate factor between {ConstantRateFactor.Finest} and {ConstantRateFactor.Coarsest}.",
        EncodeRefusal.QuantiserOutOfRange =>
            $"quantiser: a constant quantiser between {ConstantQuantiser.Finest} and {ConstantQuantiser.Coarsest}.",
        EncodeRefusal.LabelMissing => "label: a name a person reads, and not an empty one.",
        EncodeRefusal.LabelTooLong => $"label: at most {EncodeLabel.Longest} characters.",
        EncodeRefusal.OutputRootNotDeclared => "outputRoot: the name of a root the storage surface declares.",
        EncodeRefusal.OutputRootNotHeld =>
            "outputRoot: a root this process holds for writing; the roots the recordings are read from take no artefact.",
        EncodeRefusal.DefaultProfileUnknown => "defaultProfileId: the id of a profile that is defined and still offered.",
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A save is refused for one of the reasons named."),
    };

    public static string Describe(IReadOnlyList<EncodeSetRefusal> refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);

        return string.Join(" ", refusals.Select(Describe));
    }

    public static string Describe(EncodeSetRefusal refusal) => refusal switch
    {
        EncodeSetRefusal.CodecUnknown => Describe(EncodeRefusal.CodecUnknown),
        EncodeSetRefusal.EncoderUnknown => $"encoder: one of {string.Join(", ", Enum.GetNames<EncodeEncoderChoice>())}.",
        EncodeSetRefusal.ResolutionUnknown => Describe(EncodeRefusal.ResolutionUnknown),
        EncodeSetRefusal.DeinterlaceUnknown => Describe(EncodeRefusal.DeinterlaceUnknown),
        EncodeSetRefusal.EncoderNotOffered => "encoder: one of the encoders this machine offers.",
        EncodeSetRefusal.CodecNotOffered => "codec: one of the codecs this machine offers.",
        EncodeSetRefusal.CodecNotOfferedByTheEncoder => "codec: one of the codecs the chosen encoder offers on this machine.",
        EncodeSetRefusal.OutputRootNotOffered => Describe(EncodeRefusal.OutputRootNotHeld),
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A save is refused for one of the reasons named."),
    };
}

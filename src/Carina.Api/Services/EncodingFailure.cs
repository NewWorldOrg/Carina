using Carina.Domain.Encodings;

namespace Carina.Api.Services;

public enum EncodingFailure
{
    Refused = 1,

    DriverUnreachable = 2,

    DriverRefused = 3,

    NoSuchRecording = 6,

    NoSuchJob = 7,

    RecordingStillBeingWritten = 8,

    RecordingFailed = 9,

    AlreadyInTheQueue = 10,

    AlreadyEncoded = 11,

    AlreadyOver = 12,

    MovedMeanwhile = 13,

    NowhereToPutAnArtefact = 18,
}

public static class EncodeRefusals
{
    public static string Describe(IReadOnlyList<EncodeSetRefusal> refusals)
    {
        ArgumentNullException.ThrowIfNull(refusals);

        return string.Join(" ", refusals.Select(Describe));
    }

    public static string Describe(EncodeSetRefusal refusal) => refusal switch
    {
        EncodeSetRefusal.CodecUnknown => $"codec: one of {string.Join(", ", Enum.GetNames<EncodeCodec>())}.",
        EncodeSetRefusal.EncoderUnknown => $"encoder: one of {string.Join(", ", Enum.GetNames<EncodeEncoderChoice>())}.",
        EncodeSetRefusal.ResolutionUnknown => $"resolution: one of {string.Join(", ", Enum.GetNames<EncodeResolution>())}.",
        EncodeSetRefusal.DeinterlaceUnknown => $"deinterlace: one of {string.Join(", ", Enum.GetNames<Deinterlace>())}.",
        EncodeSetRefusal.EncoderNotOffered => "encoder: one of the encoders this machine offers.",
        EncodeSetRefusal.CodecNotOffered => "codec: one of the codecs this machine offers.",
        EncodeSetRefusal.CodecNotOfferedByTheEncoder => "codec: one of the codecs the chosen encoder offers on this machine.",
        EncodeSetRefusal.OutputRootNotOffered =>
            "outputRoot: a root this process holds for writing; the roots the recordings are read from take no artefact.",
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A save is refused for one of the reasons named."),
    };
}

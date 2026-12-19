namespace Carina.Domain.Encodings;

public sealed record EncodeQualityCase
{
    public const string VersionUnread = "unread";

    public const int LongestVersion = 64;

    public const int FirstRevision = 1;

    private readonly int revision = FirstRevision;

    public EncodeQualityCase(
        string ffmpegVersion,
        EncodeEncoder encoder,
        EncodeCodec codec,
        EncodeResolution resolution,
        Deinterlace deinterlace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegVersion);

        if (ffmpegVersion.Length > LongestVersion || ffmpegVersion.Trim().Length != ffmpegVersion.Length)
        {
            throw new ArgumentException(
                $"A version is at most {LongestVersion} characters and carries no surrounding space.",
                nameof(ffmpegVersion));
        }

        FfmpegVersion = ffmpegVersion;
        Encoder = EncodeShapes.Named(encoder);
        Codec = EncodeShapes.Named(codec);
        Resolution = EncodeShapes.Named(resolution);
        Deinterlace = EncodeShapes.Named(deinterlace);
    }

    public string FfmpegVersion { get; }

    public EncodeEncoder Encoder { get; }

    public EncodeCodec Codec { get; }

    public EncodeResolution Resolution { get; }

    public Deinterlace Deinterlace { get; }

    public int Revision
    {
        get => revision;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, FirstRevision);

            revision = value;
        }
    }

    public bool IsOfTheShapeOf(EncodeQualityCase other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Encoder == other.Encoder && Codec == other.Codec && Resolution == other.Resolution && Deinterlace == other.Deinterlace;
    }

    public bool IsMeasured => EncodeEncoders.OnTheCard(Encoder);

    public bool IsRead => !string.Equals(FfmpegVersion, VersionUnread, StringComparison.Ordinal);

    public EncodeQualityCase Baseline
        => new(FfmpegVersion, EncodeEncoder.Software, EncodeCodec.H264, Resolution, Deinterlace) { Revision = Revision };

    public EncodeProfile Encoding(EncodeRate rate, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(rate);

        return EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel($"{Codec} {Resolution} {Deinterlace}"),
            Codec,
            Resolution,
            Deinterlace,
            rate.RateFactor,
            rate.Quantiser,
            at);
    }
}

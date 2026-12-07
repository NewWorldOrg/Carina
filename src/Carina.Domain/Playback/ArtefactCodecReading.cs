using Carina.Domain.Encodings;

namespace Carina.Domain.Playback;

public sealed record ArtefactCodecReading
{
    public const string TagSafariPlays = "hvc1";

    private ArtefactCodecReading(bool read, EncodeCodec? codec, string? tag, string note, Exception? cause = null)
    {
        Read = read;
        Codec = codec;
        Tag = tag;
        Note = note;
        Cause = cause;
    }

    public bool Read { get; }

    public EncodeCodec? Codec { get; }

    public string? Tag { get; }

    public string Note { get; }

    public Exception? Cause { get; }

    public bool TaggedTheWaySafariPlays => string.Equals(Tag, TagSafariPlays, StringComparison.Ordinal);

    public static ArtefactCodecReading Of(EncodeCodec codec, string? tag = null)
    {
        EncodeCodec named = EncodeShapes.Named(codec);
        string? written = string.IsNullOrWhiteSpace(tag) ? null : tag;

        return new ArtefactCodecReading(true, named, written, written is null ? named.ToString() : $"{named} ({written})");
    }

    public static ArtefactCodecReading Neither(string said)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(said);

        return new ArtefactCodecReading(true, null, null, said);
    }

    public static ArtefactCodecReading Unread(string note, Exception? cause = null)
    {
        ArgumentNullException.ThrowIfNull(note);

        return new ArtefactCodecReading(false, null, null, note, cause);
    }
}

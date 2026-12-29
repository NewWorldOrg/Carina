namespace Carina.Domain.Segments;

public enum LearningDataKind : byte
{
    SoundFingerprints = 1,
    Loudness = 2,
    ChannelDifferences = 3,
    FrameLights = 4,
    CornerOutlines = 5,
    CaptionPresence = 6,
    CaptionLines = 7,
}

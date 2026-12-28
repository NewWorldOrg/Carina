namespace Carina.Domain.Segments;

public enum CaptionLineKind : byte
{
    Nothing = 1,

    Words = 2,

    SongMark = 3,

    Lyrics = 4,

    SongMarkAndWords = 5,
}

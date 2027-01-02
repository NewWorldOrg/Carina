namespace Carina.Domain.Segments;

public enum SpeechModelRefusal
{
    NoSuchModel = 1,

    NotReady = 2,

    Chosen = 3,

    InUse = 4,

    Downloading = 5,

    Waiting = 6,

    NotDeleted = 7,
}

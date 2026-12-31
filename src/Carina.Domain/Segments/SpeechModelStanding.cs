namespace Carina.Domain.Segments;

public enum SpeechModelState
{
    Idle = 0,

    InUse = 1,

    Downloading = 2,

    Failed = 3,
}

public enum SpeechModelFailure
{
    NoSpace = 1,

    Unreachable = 2,

    NotWritable = 3,

    Damaged = 4,
}

public sealed record SpeechModelSetback(SpeechModelFailure Failure, long? Short = null);

public sealed record SpeechModelStanding(SpeechModel Model, SpeechModelState State, long? Received = null, SpeechModelSetback? Setback = null);

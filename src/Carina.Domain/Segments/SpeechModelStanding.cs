namespace Carina.Domain.Segments;

public enum SpeechModelState
{
    Missing = 0,

    Waiting = 1,

    Downloading = 2,

    Failed = 3,

    Checking = 4,

    Ready = 5,

    InUse = 6,
}

public enum SpeechModelFailure
{
    NoSpace = 1,

    Unreachable = 2,

    NotWritable = 3,

    Damaged = 4,
}

public sealed record SpeechModelSetback(SpeechModelFailure Failure, long? Short = null);

public sealed record SpeechModelStanding(SpeechModel Model, SpeechModelState State, long? Received = null, SpeechModelSetback? Setback = null)
{
    public bool CanBeChosen => State is SpeechModelState.Ready or SpeechModelState.InUse;
}

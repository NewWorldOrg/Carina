namespace Carina.Infrastructure.Collection;

public enum VisitEnding
{
    Unsaid = 0,

    SessionRefused = 1,

    TuneFailed = 2,

    StreamNotOpened = 3,

    StreamEnded = 4,

    CalledOff = 5,

    VisitRanOutOfTime = 6,

    StreamBroke = 7,

    LockLost = 8,

    WritingRanOutOfTime = 9,

    DriverUnreachable = 10,
}

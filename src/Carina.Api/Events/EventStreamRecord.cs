namespace Carina.Api.Events;

public sealed class EventStreamRecord(ILogger<EventStreamRecord> logger)
{
    private int listenersTurnedAway;

    private int readersTurnedAway;

    private int feedsStoppedShort;

    public void ListenerTurnedAway(int limit)
    {
        if (Interlocked.Increment(ref listenersTurnedAway) is 1)
        {
            logger.LogWarning(
                "All {Limit} signal listeners are taken; a new one was turned away, "
                + "and this is not written again until one is seated",
                limit);
        }
    }

    public void ListenerSeated()
    {
        if (Interlocked.Exchange(ref listenersTurnedAway, 0) is var turnedAway and > 0)
        {
            logger.LogInformation(
                "A signal listener is seated again after {TurnedAway} were turned away",
                turnedAway);
        }
    }

    public void ReaderTurnedAway(int limit)
    {
        if (Interlocked.Increment(ref readersTurnedAway) is 1)
        {
            logger.LogWarning(
                "All {Limit} bulk programme feed readers are taken; a new one was turned away, "
                + "and this is not written again until one is seated",
                limit);
        }
    }

    public void ReaderSeated()
    {
        if (Interlocked.Exchange(ref readersTurnedAway, 0) is var turnedAway and > 0)
        {
            logger.LogInformation(
                "A bulk programme feed reader is seated again after {TurnedAway} were turned away",
                turnedAway);
        }
    }

    public void FeedStoppedShort(TimeSpan statementTimeout, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (Interlocked.Increment(ref feedsStoppedShort) is 1)
        {
            logger.LogWarning(
                failure,
                "The bulk programme feed stopped short because the store took longer than {StatementTimeoutSeconds} second(s); "
                + "the reader is told to ask again, and this is not written again until a read is answered in time",
                statementTimeout.TotalSeconds);
        }
    }

    public void FeedRead()
    {
        if (Interlocked.Exchange(ref feedsStoppedShort, 0) is var stoppedShort and > 0)
        {
            logger.LogInformation(
                "The bulk programme feed is read in time again after {StoppedShort} read(s) stopped short",
                stoppedShort);
        }
    }
}

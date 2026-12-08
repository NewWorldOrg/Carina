using Carina.Domain.Driver;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Driver;

public static class SessionStopTelling
{
    public const string NotReached =
        "The driver could not be reached to stop the {Purpose} session {SessionId} ({Failure}); it is not asked "
        + "again, so the session stays with the driver until the driver ends it.";

    public static void TellIfNotReached(
        ILogger logger,
        DriverCall<SessionSnapshot> stopped,
        string purpose,
        SessionId session,
        bool theDriverWasAlreadyLost)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(stopped);
        ArgumentNullException.ThrowIfNull(purpose);

        if (stopped.Outcome is not DriverCallOutcome.Unreachable)
        {
            return;
        }

        logger.Log(
            theDriverWasAlreadyLost ? LogLevel.Debug : LogLevel.Warning,
            stopped.Cause,
            NotReached,
            purpose,
            session.Value,
            stopped.Failure);
    }
}

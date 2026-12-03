using Puppis.Contracts;

namespace Carina.Domain.Streaming;

public interface ILiveSessionManager
{
    Task<LiveJoin> JoinAsync(LiveSessionKey key, CancellationToken cancellationToken);

    Task<SessionId?> StopIfNobodyIsWatchingAsync(LiveSessionKey key, CancellationToken cancellationToken);

    Task<LiveHandover> HandOverAsync(LiveChannelKey channel, CancellationToken cancellationToken);

    IDisposable Reach(LiveChannelKey channel, SessionId? replacing);
}

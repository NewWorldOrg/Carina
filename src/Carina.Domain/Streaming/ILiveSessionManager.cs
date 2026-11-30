namespace Carina.Domain.Streaming;

public interface ILiveSessionManager
{
    Task<LiveJoin> JoinAsync(LiveSessionKey key, CancellationToken cancellationToken);

    Task StopIfNobodyIsWatchingAsync(LiveSessionKey key, CancellationToken cancellationToken);

    Task<LiveHandover> HandOverAsync(LiveChannelKey channel, CancellationToken cancellationToken);

    IDisposable Reach(LiveChannelKey channel);
}

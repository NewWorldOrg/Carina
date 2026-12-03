using Carina.Domain.Streaming;

using Puppis.Contracts;

namespace Carina.Api.Live;

public static class LiveSeating
{
    public static Task<(LiveSessionKey Key, LiveJoin Join)> JoinAsync(
        ILiveSessionManager sessions,
        ISoundOnAir onAir,
        LiveSessionKey asked,
        CancellationToken cancellationToken)
        => JoinAsync(sessions, onAir, asked, static _ => { }, null, cancellationToken);

    public static async Task<(LiveSessionKey Key, LiveJoin Join)> JoinAsync(
        ILiveSessionManager sessions,
        ISoundOnAir onAir,
        LiveSessionKey asked,
        Action<LiveSessionKey> seating,
        SessionId? replacing,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(onAir);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(seating);

        using (sessions.Reach(new LiveChannelKey(asked.Network, asked.Service), replacing))
        {
            AnnouncedSound announced = await onAir.AnnouncedAsync(asked.Network, asked.Service, cancellationToken);
            LiveSessionKey key = asked.Taking(SoundArrangement.Of(announced).Reaching(asked.Sound));

            seating(key);

            return (key, await sessions.JoinAsync(key, cancellationToken));
        }
    }
}

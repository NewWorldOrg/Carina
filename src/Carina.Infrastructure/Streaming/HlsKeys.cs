using System.Security.Cryptography;
using System.Text;

using Carina.Domain.Auth;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Streaming;

public sealed class HlsKeys(HlsSettings settings, TimeProvider clock, ILogger<HlsKeys> logger) : IHlsKeys, IAsyncDisposable
{
    private readonly Lock gate = new();

    private readonly Dictionary<string, HlsRendition> held = new(StringComparer.Ordinal);

    private bool disposed;

    private int refusedForBeingFull;

    public int Count
    {
        get
        {
            lock (gate)
            {
                return held.Count;
            }
        }
    }

    public IssuedHlsKey? Issue(ILiveViewing seat, Subject watcher, LiveSessionKey watched)
    {
        ArgumentNullException.ThrowIfNull(seat);
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(watched);

        return Issue(watcher, holding => new LiveHlsRendition(holding, seat, watched, settings, clock, logger, Forget));
    }

    public IssuedHlsKey? Issue(IOnTheFlyViewing transcode, Subject watcher, RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(transcode);
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(recording);

        return Issue(watcher, holding => new RecordingHlsRendition(holding, transcode, recording, settings, clock, logger, Forget));
    }

    public async Task<int> LetGoOfAsync(Subject watcher, RecordingId recording)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(recording);

        List<RecordingHlsRendition> leaving;

        lock (gate)
        {
            leaving =
            [
                .. held.Values
                    .OfType<RecordingHlsRendition>()
                    .Where(rendition => rendition.Watcher.Equals(watcher) && rendition.Recording.Equals(recording)),
            ];

            foreach (RecordingHlsRendition rendition in leaving)
            {
                held.Remove(rendition.Digest);
            }
        }

        foreach (RecordingHlsRendition rendition in leaving)
        {
            rendition.Close();
        }

        await Task.WhenAll(leaving.Select(rendition => rendition.Life));

        return leaving.Count;
    }

    public IHlsRendition? Find(string? offered)
    {
        if (!Unguessable.IsOne(offered))
        {
            return null;
        }

        HlsRendition? found;

        lock (gate)
        {
            if (!held.TryGetValue(DigestOf(offered!), out found))
            {
                return null;
            }

            if (found.HasLapsed(clock.GetUtcNow()))
            {
                held.Remove(found.Digest);
            }
            else
            {
                found.Asked();

                return found;
            }
        }

        found.Close();

        return null;
    }

    public void LetGo(string? offered)
    {
        if (!Unguessable.IsOne(offered))
        {
            return;
        }

        HlsRendition? found;

        lock (gate)
        {
            if (!held.Remove(DigestOf(offered!), out found))
            {
                return;
            }
        }

        found.Close();
    }

    public int RevokeEverythingOf(Subject watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);

        List<HlsRendition> revoked;

        lock (gate)
        {
            revoked = [.. held.Values.Where(rendition => rendition.Watcher.Equals(watcher))];

            foreach (HlsRendition rendition in revoked)
            {
                held.Remove(rendition.Digest);
            }
        }

        foreach (HlsRendition rendition in revoked)
        {
            rendition.Close();
        }

        return revoked.Count;
    }

    public async ValueTask DisposeAsync()
    {
        List<HlsRendition> closing;

        lock (gate)
        {
            disposed = true;
            closing = [.. held.Values];
            held.Clear();
        }

        foreach (HlsRendition rendition in closing)
        {
            rendition.Close();
        }

        await Task.WhenAll(closing.Select(rendition => rendition.Life));
    }

    private IssuedHlsKey? Issue(Subject watcher, Func<HlsHolding, HlsRendition> making)
    {
        string key = Unguessable.Issue();
        HlsRendition? made;
        HlsRendition? displaced = null;
        bool firstRefused;
        int refusedUntilNow = 0;

        lock (gate)
        {
            bool full = !disposed && held.Count >= settings.MostHeldAtOnce;

            made = disposed || full ? null : Kept(key, watcher, making, out displaced);
            firstRefused = full && ++refusedForBeingFull is 1;

            if (made is not null)
            {
                refusedUntilNow = refusedForBeingFull;
                refusedForBeingFull = 0;
            }
        }

        if (firstRefused)
        {
            logger.LogWarning(
                "All {Limit} playlists that are held at once are held; a new one was refused, "
                + "and this is not written again until one is issued",
                settings.MostHeldAtOnce);
        }

        if (made is null)
        {
            return null;
        }

        if (refusedUntilNow > 0)
        {
            logger.LogInformation("A playlist is issued again after {Refused} were refused", refusedUntilNow);
        }

        displaced?.Close();
        made.Start();

        return new IssuedHlsKey(key, made);
    }

    private HlsRendition Kept(
        string key,
        Subject watcher,
        Func<HlsHolding, HlsRendition> making,
        out HlsRendition? displaced)
    {
        displaced = null;

        if (held.Values.Count(rendition => rendition.Watcher.Equals(watcher)) >= settings.MostHeldPerWatcher)
        {
            displaced = held.Values
                .Where(rendition => rendition.Watcher.Equals(watcher))
                .MinBy(rendition => rendition.AskedAt);
            held.Remove(displaced!.Digest);
        }

        HlsRendition made = making(new HlsHolding(DigestOf(key), watcher));
        held[made.Digest] = made;

        return made;
    }

    private static string DigestOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private void Forget(HlsRendition lapsed)
    {
        lock (gate)
        {
            if (held.TryGetValue(lapsed.Digest, out HlsRendition? kept) && ReferenceEquals(kept, lapsed))
            {
                held.Remove(lapsed.Digest);
            }
        }

        lapsed.Close();
    }
}

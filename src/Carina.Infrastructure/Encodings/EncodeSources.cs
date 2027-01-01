using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Encodings;

public enum EncodeSourceStanding
{
    Found = 1,

    NotThere = 2,

    OutOfReach = 3,
}

public sealed record EncodeSource
{
    public static readonly EncodeSource NotThere = new(EncodeSourceStanding.NotThere, null);

    public static readonly EncodeSource OutOfReach = new(EncodeSourceStanding.OutOfReach, null);

    private EncodeSource(EncodeSourceStanding standing, FileInfo? file)
    {
        Standing = standing;
        File = file;
    }

    public EncodeSourceStanding Standing { get; }

    public FileInfo? File { get; }

    public static EncodeSource At(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return new EncodeSource(EncodeSourceStanding.Found, file);
    }
}

public sealed class EncodeSources(IOutputRootMounts mounts, TimeProvider clock)
{
    public static readonly TimeSpan SetAsideFor = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DateTimeOffset> setAside = new(StringComparer.Ordinal);

    public IReadOnlyList<OutputRoot> WithinReach()
        => [.. mounts.All()
            .Where(mounted => !IsSetAside(mounted.Root) && Directory.Exists(mounted.Path))
            .Select(mounted => mounted.Root)];

    public async Task<EncodeSource> FindAsync(OutputRoot root, RecordingFileName fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(fileName);
        cancellationToken.ThrowIfCancellationRequested();

        if (mounts.WhereIs(root) is not { } room)
        {
            return Away(root);
        }

        FileInfo held = new(Path.Combine(room, fileName.Value));

        if (held.Exists)
        {
            return EncodeSource.At(held);
        }

        if (!Directory.Exists(room))
        {
            return Away(root);
        }

        OutputRootSecondLook look = await mounts.LookAgainAsync(root, cancellationToken);

        return look.Standing switch
        {
            SecondLookStanding.NotAsked => EncodeSource.NotThere,
            SecondLookStanding.Seen => Seen(root, room, look.Path!, fileName),
            _ => Away(root),
        };
    }

    private EncodeSource Seen(OutputRoot root, string room, string seenAt, RecordingFileName fileName)
    {
        if (string.Equals(seenAt, room, StringComparison.Ordinal))
        {
            return EncodeSource.NotThere;
        }

        FileInfo moved = new(Path.Combine(seenAt, fileName.Value));

        if (moved.Exists)
        {
            return EncodeSource.At(moved);
        }

        return Directory.Exists(seenAt) ? EncodeSource.NotThere : Away(root);
    }

    private EncodeSource Away(OutputRoot root)
    {
        setAside[root.Value] = clock.GetUtcNow();

        return EncodeSource.OutOfReach;
    }

    private bool IsSetAside(OutputRoot root)
        => setAside.TryGetValue(root.Value, out DateTimeOffset at) && clock.GetUtcNow() - at < SetAsideFor;
}

using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public enum RecordingSourceStanding
{
    Found = 1,

    NotThere = 2,

    OutOfReach = 3,
}

public sealed record RecordingSource
{
    public static readonly RecordingSource NotThere = new(RecordingSourceStanding.NotThere, null);

    public static readonly RecordingSource OutOfReach = new(RecordingSourceStanding.OutOfReach, null);

    private RecordingSource(RecordingSourceStanding standing, FileInfo? file)
    {
        Standing = standing;
        File = file;
    }

    public RecordingSourceStanding Standing { get; }

    public FileInfo? File { get; }

    public static RecordingSource At(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return new RecordingSource(RecordingSourceStanding.Found, file);
    }
}

public sealed class RecordingSources(IOutputRootMounts mounts, TimeProvider clock)
{
    public static readonly TimeSpan SetAsideFor = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DateTimeOffset> setAside = new(StringComparer.Ordinal);

    public RecordingReads Reads => mounts.Reads;

    public IReadOnlyList<OutputRoot> WithinReach()
        => [.. mounts.All()
            .Where(mounted => !IsSetAside(mounted.Root) && Directory.Exists(mounted.Path))
            .Select(mounted => mounted.Root)];

    public IReadOnlyList<OutputRoot> NotSetAside(IEnumerable<OutputRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        return [.. roots.Where(root => !IsSetAside(root))];
    }

    public async Task<RecordingSource> FindAsync(OutputRoot root, RecordingFileName fileName, CancellationToken cancellationToken)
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
            return RecordingSource.At(held);
        }

        if (!Directory.Exists(room))
        {
            return Away(root);
        }

        OutputRootSecondLook look = await mounts.LookAgainAsync(root, cancellationToken);

        return look.Standing switch
        {
            SecondLookStanding.NotAsked => RecordingSource.NotThere,
            SecondLookStanding.Seen => Seen(root, room, look.Path!, fileName),
            _ => Away(root),
        };
    }

    private RecordingSource Seen(OutputRoot root, string room, string seenAt, RecordingFileName fileName)
    {
        if (string.Equals(seenAt, room, StringComparison.Ordinal))
        {
            return RecordingSource.NotThere;
        }

        FileInfo moved = new(Path.Combine(seenAt, fileName.Value));

        if (moved.Exists)
        {
            return RecordingSource.At(moved);
        }

        return Directory.Exists(seenAt) ? RecordingSource.NotThere : Away(root);
    }

    private RecordingSource Away(OutputRoot root)
    {
        setAside[root.Value] = clock.GetUtcNow();

        return RecordingSource.OutOfReach;
    }

    private bool IsSetAside(OutputRoot root)
        => setAside.TryGetValue(root.Value, out DateTimeOffset at) && clock.GetUtcNow() - at < SetAsideFor;
}

using System.Collections.Concurrent;

using Carina.Domain.Integrity;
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

    public static readonly RecordingSource NotThereOnAConfirmedDisk = NotThere with { DiskIsConfirmed = true };

    public static readonly RecordingSource OutOfReach = new(RecordingSourceStanding.OutOfReach, null);

    private RecordingSource(RecordingSourceStanding standing, FileInfo? file)
    {
        Standing = standing;
        File = file;
    }

    public RecordingSourceStanding Standing { get; }

    public FileInfo? File { get; }

    public bool DiskIsConfirmed { get; private init; }

    public static RecordingSource At(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return new RecordingSource(RecordingSourceStanding.Found, file);
    }
}

public sealed class RecordingSources(IOutputRootMounts mounts, BoundedDiskReads reads, TimeProvider clock)
{
    public static readonly TimeSpan SetAsideFor = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DateTimeOffset> setAside = new(StringComparer.Ordinal);

    public RecordingReads Reads => mounts.Reads;

    public async Task<IReadOnlyList<OutputRoot>> WithinReachAsync(CancellationToken cancellationToken)
    {
        StorageRootPath[] offered = [.. mounts.All().Where(mounted => !IsSetAside(mounted.Root))];
        bool[] there = await Task.WhenAll(offered.Select(mounted => IsThereAsync(mounted, cancellationToken)));

        return [.. offered.Where((_, place) => there[place]).Select(mounted => mounted.Root)];
    }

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

        RecordingSource held = await LookInAsync(root, room, fileName, cancellationToken);

        if (held.Standing is not RecordingSourceStanding.NotThere)
        {
            return held;
        }

        OutputRootSecondLook look = await mounts.LookAgainAsync(root, cancellationToken);

        return look.Standing switch
        {
            SecondLookStanding.NotAsked => RecordingSource.NotThere,
            SecondLookStanding.Seen when string.Equals(look.Path, room, StringComparison.Ordinal)
                => RecordingSource.NotThereOnAConfirmedDisk,
            SecondLookStanding.Seen => await LookWhereTheDriverSeesItAsync(root, look.Path!, fileName, cancellationToken),
            _ => Away(root),
        };
    }

    private async Task<RecordingSource> LookWhereTheDriverSeesItAsync(
        OutputRoot root,
        string room,
        RecordingFileName fileName,
        CancellationToken cancellationToken)
    {
        RecordingSource held = await LookInAsync(root, room, fileName, cancellationToken);

        return held.Standing is RecordingSourceStanding.NotThere ? RecordingSource.NotThereOnAConfirmedDisk : held;
    }

    private async Task<bool> IsThereAsync(StorageRootPath mounted, CancellationToken cancellationToken)
    {
        BoundedRead<bool> look = await reads.ReadAsync(mounted.Root, () => Directory.Exists(mounted.Path), cancellationToken);

        if (!look.Answered)
        {
            Away(mounted.Root);
        }

        return look is { Answered: true, Value: true };
    }

    private async Task<RecordingSource> LookInAsync(
        OutputRoot root,
        string room,
        RecordingFileName fileName,
        CancellationToken cancellationToken)
    {
        BoundedRead<RecordingSource> look = await reads.ReadAsync(
            root,
            () => Look(room, Path.Combine(room, fileName.Value)),
            cancellationToken);

        return look is { Answered: true, Value: { Standing: not RecordingSourceStanding.OutOfReach } seen }
            ? seen
            : Away(root);
    }

    private static RecordingSource Look(string room, string path)
    {
        FileInfo held = new(path);

        if (held.Exists)
        {
            return RecordingSource.At(held);
        }

        return Directory.Exists(room) ? RecordingSource.NotThere : RecordingSource.OutOfReach;
    }

    private RecordingSource Away(OutputRoot root)
    {
        setAside[root.Value] = clock.GetUtcNow();

        return RecordingSource.OutOfReach;
    }

    private bool IsSetAside(OutputRoot root)
        => setAside.TryGetValue(root.Value, out DateTimeOffset at) && clock.GetUtcNow() - at < SetAsideFor;
}

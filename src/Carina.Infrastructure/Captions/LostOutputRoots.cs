using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Captions;

public readonly record struct OutputRootLook(bool HoldsAnything, Exception? Unreadable);

public sealed class LostOutputRoots
{
    private readonly ConcurrentDictionary<OutputRoot, byte> lost = new();

    public static OutputRootLook Look(string path)
    {
        try
        {
            return new OutputRootLook(Directory.EnumerateFileSystemEntries(path).Any(), null);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return new OutputRootLook(false, unreadable);
        }
    }

    public bool IsNews(OutputRoot root) => lost.TryAdd(root, 0);

    public bool CameBack(OutputRoot root) => lost.TryRemove(root, out _);
}

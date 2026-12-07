using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Captions;

public readonly record struct OutputRootLook(bool HoldsAnything, Exception? Unreadable);

public sealed class LostOutputRoots
{
    private const string HoldsNothing = "holds nothing";

    private readonly ConcurrentDictionary<OutputRoot, string> lost = new();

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

    public bool IsNews(OutputRoot root, Exception? unreadable)
    {
        string standing = unreadable?.GetType().FullName ?? HoldsNothing;
        bool news = !lost.TryGetValue(root, out string? last) || !string.Equals(last, standing, StringComparison.Ordinal);

        lost[root] = standing;

        return news;
    }

    public bool CameBack(OutputRoot root) => lost.TryRemove(root, out _);
}

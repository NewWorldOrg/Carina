using System.Collections.Concurrent;

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class DiskFolderLooks(IDiskFolderSight sight, TimeProvider clock)
{
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<string, DiskFolderLook> held = new(StringComparer.Ordinal);

    public async Task<IReadOnlySet<string>> OutOfSightAsync(
        IReadOnlyCollection<DiskFolder> folders,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folders);

        DiskFolder[] asked = [.. folders];
        bool[] seen = await Task.WhenAll(asked.Select(folder => SeesAsync(folder, cancellationToken)));

        return asked.Where((_, index) => !seen[index]).Select(folder => folder.Value).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<bool> SeesAsync(DiskFolder folder, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();

        if (held.TryGetValue(folder.Value, out DiskFolderLook? before) && now - before.At < DiskPrecheckService.FreshForAStart)
        {
            return before.Seen;
        }

        bool seen = await LookAsync(folder, cancellationToken);
        held[folder.Value] = new DiskFolderLook(now, seen);

        return seen;
    }

    private async Task<bool> LookAsync(DiskFolder folder, CancellationToken cancellationToken)
    {
        try
        {
            return await sight
                .SeesAsync(folder, prepared: true, cancellationToken)
                .WaitAsync(Longest, clock, cancellationToken);
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private sealed record DiskFolderLook(DateTimeOffset At, bool Seen);
}

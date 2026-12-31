using System.Collections.Concurrent;

namespace Carina.BroadcastTestSupport;

internal static class BroadcastsWrittenOnce
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Written = new(StringComparer.Ordinal);

    private static readonly Lazy<string> Room = new(RoomUntilTheProcessEnds);

    public static async Task<string> CopyAsync(SyntheticBroadcast broadcast, string path, CancellationToken cancellationToken)
    {
        string what = broadcast.WhatIsWritten();
        Lazy<Task<string>> writing = Written.GetOrAdd(what, _ => new Lazy<Task<string>>(() => FirstAsync(broadcast)));

        try
        {
            await using FileStream kept = File.OpenRead(await writing.Value.WaitAsync(cancellationToken));
            await using FileStream copy = File.Create(path);
            await kept.CopyToAsync(copy, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            Written.TryRemove(KeyValuePair.Create(what, writing));

            throw;
        }

        return path;
    }

    private static Task<string> FirstAsync(SyntheticBroadcast broadcast)
        => broadcast.WriteAfreshAsync(
            Path.Combine(Room.Value, Guid.NewGuid().ToString("N") + SyntheticBroadcast.TransportStream),
            CancellationToken.None);

    private static string RoomUntilTheProcessEnds()
    {
        DirectoryInfo room = Directory.CreateTempSubdirectory("carina-written-once-");

        AppDomain.CurrentDomain.ProcessExit += (_, _) => room.Delete(recursive: true);

        return room.FullName;
    }
}

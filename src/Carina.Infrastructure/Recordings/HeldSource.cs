using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class HeldSource : IDisposable
{
    private readonly RecordingRead reading;

    private HeldSource(RecordingRead reading, string path)
    {
        this.reading = reading;
        Path = path;
    }

    public string Path { get; }

    public static async Task<HeldSource?> OfAsync(
        IOutputRootMounts mounts,
        BoundedDiskReads reads,
        Recording recording,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(recording);

        RecordingRead reading = mounts.Reads.Begin(recording.Id, recording.OutputRoot);
        HeldSource? held = null;

        try
        {
            if (await FindAsync(mounts, reads, reading.Root, recording.FileName, cancellationToken) is { } path)
            {
                held = new HeldSource(reading, path);
            }

            return held;
        }
        finally
        {
            if (held is null)
            {
                reading.Dispose();
            }
        }
    }

    public static async Task<string?> FindAsync(
        IOutputRootMounts mounts,
        BoundedDiskReads reads,
        OutputRoot root,
        RecordingFileName fileName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(fileName);

        return mounts.WhereIs(root) is { } mounted
               && System.IO.Path.Combine(mounted, fileName.Value) is { } path
               && await reads.ReadAsync(root, () => File.Exists(path), cancellationToken) is { Answered: true, Value: true }
            ? path
            : null;
    }

    public void Dispose() => reading.Dispose();
}

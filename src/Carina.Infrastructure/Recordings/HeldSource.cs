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
            string? path = mounts.WhereIs(reading.Root) is { } mounted
                ? System.IO.Path.Combine(mounted, recording.FileName.Value)
                : null;

            if (path is not null && await IsThereAsync(reads, reading.Root, path, cancellationToken))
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

    public void Dispose() => reading.Dispose();

    private static async Task<bool> IsThereAsync(
        BoundedDiskReads reads,
        OutputRoot disk,
        string path,
        CancellationToken cancellationToken)
        => await reads.ReadAsync(disk, () => File.Exists(path), cancellationToken) is { Answered: true, Value: true };
}

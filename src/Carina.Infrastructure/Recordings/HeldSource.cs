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

    public static HeldSource? Of(IOutputRootMounts mounts, Recording recording)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        ArgumentNullException.ThrowIfNull(recording);

        RecordingRead reading = mounts.Reads.Begin(recording.Id, recording.OutputRoot);
        string? held = mounts.WhereIs(reading.Root) is { } mounted
            ? System.IO.Path.Combine(mounted, recording.FileName.Value)
            : null;

        if (held is not null && File.Exists(held))
        {
            return new HeldSource(reading, held);
        }

        reading.Dispose();

        return null;
    }

    public void Dispose() => reading.Dispose();
}

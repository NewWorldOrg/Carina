using Carina.Domain.Base;

namespace Carina.Domain.Recordings;

public sealed class RecordingDisk
{
    private RecordingDisk()
    {
    }

    public OutputRoot Name { get; private set; } = null!;

    public DiskFolder? Folder { get; private set; }

    public bool InUse { get; private set; }

    public bool Fixed { get; private set; }

    public DateTime ChangedAt { get; private set; }

    public static RecordingDisk Found(OutputRoot name, DiskFolder folder, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return Rehydrate(name, folder, inUse: false, isFixed: false, at);
    }

    public static RecordingDisk Configured(OutputRoot name, bool inUse, DateTime at)
        => Rehydrate(name, null, inUse, isFixed: false, at);

    public static RecordingDisk Rehydrate(OutputRoot name, DiskFolder? folder, bool inUse, bool isFixed, DateTime changedAt)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (isFixed && !inUse)
        {
            throw new ArgumentException(
                $"New recordings are fixed to a disk only while it is in use, and '{name.Value}' is not.",
                nameof(isFixed));
        }

        return new RecordingDisk
        {
            Name = name,
            Folder = folder,
            InUse = inUse,
            Fixed = isFixed,
            ChangedAt = UtcTimes.Required(changedAt, nameof(changedAt)),
        };
    }

    public RecordingDisk SeenIn(DiskFolder folder, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return Rehydrate(Name, folder, InUse, Fixed, at);
    }

    public RecordingDisk WithoutAFolder(DateTime at) => Rehydrate(Name, null, InUse, Fixed, at);

    public RecordingDisk Switched(bool inUse, DateTime at) => Rehydrate(Name, Folder, inUse, inUse && Fixed, at);

    public RecordingDisk Pinned(bool isFixed, DateTime at) => Rehydrate(Name, Folder, InUse, isFixed, at);
}

using Carina.Domain.Recordings;

namespace Carina.Infrastructure.Recordings;

public sealed class LocalDiskFolderSight(RecordingSettings settings, BoundedDiskReads reads) : IDiskFolderSight
{
    private const string KeptApartFromOutputRoots = "folder/";

    public async Task<bool> SeesAsync(DiskFolder folder, bool prepared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);

        string path = prepared ? folder.RoomUnder(settings.DisksFolder) : Path.Combine(settings.DisksFolder, folder.Value);
        BoundedRead<bool> seen = await reads.ReadAsync(
            KeptApartFromOutputRoots + folder.Value,
            () => Directory.Exists(path),
            cancellationToken);

        return seen.Answered && seen.Value;
    }
}

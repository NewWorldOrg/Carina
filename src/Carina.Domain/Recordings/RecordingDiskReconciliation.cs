namespace Carina.Domain.Recordings;

public sealed record RecordingDiskReconciliation(
    IReadOnlyList<RecordingDisk> Unseated,
    IReadOnlyList<RecordingDisk> Seated)
{
    public bool WritesNothing => Unseated.Count is 0 && Seated.Count is 0;

    public static RecordingDiskReconciliation Of(
        IReadOnlyList<RecordingDisk> rows,
        IReadOnlyList<DiskSighting> seen,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(seen);

        Dictionary<OutputRoot, RecordingDisk> byName = rows.ToDictionary(row => row.Name);
        Dictionary<DiskFolder, OutputRoot> nowIn = seen.ToDictionary(sighting => sighting.Folder, sighting => sighting.Name);

        return new RecordingDiskReconciliation(
            [
                .. rows
                    .Where(row => row.Folder is { } folder
                        && nowIn.TryGetValue(folder, out OutputRoot? holder)
                        && !holder.Equals(row.Name))
                    .Select(row => row.WithoutAFolder(at)),
            ],
            [
                .. seen
                    .Where(sighting => !sighting.Folder.Equals(byName.GetValueOrDefault(sighting.Name)?.Folder))
                    .Select(sighting => byName.TryGetValue(sighting.Name, out RecordingDisk? row)
                        ? row.SeenIn(sighting.Folder, at)
                        : RecordingDisk.Found(sighting.Name, sighting.Folder, at)),
            ]);
    }
}

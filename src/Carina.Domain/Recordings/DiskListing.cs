using Puppis.Contracts;

namespace Carina.Domain.Recordings;

public enum DiskState
{
    InUse = 1,

    NotInUse = 2,

    Missing = 3,

    NotWritable = 4,
}

public enum DiskReason
{
    NoRoomLeft = 1,

    NotWritable = 2,

    Unmeasured = 3,

    SharesADisk = 4,

    InsideAnotherPlace = 5,

    NameUsedTwice = 6,

    FolderTaken = 7,

    FilesUpTo4GB = 8,

    HiddenFromTheApp = 9,

    Other = 10,

    NameReserved = 11,
}

public enum DiskMoveState
{
    Moving = 1,

    WaitingForRecording = 2,

    Ended = 3,
}

public sealed record DiskTally(OutputRoot Disk, int Recordings, long Bytes, int InFlight);

public sealed record DiskMoveSummary(OutputRoot To, int Total, int Done, int Failed, DiskMoveState State);

public sealed record MoveSurroundings(bool StartIsNear, IReadOnlySet<OutputRoot> WrittenTo)
{
    public static readonly MoveSurroundings Clear = new(false, new HashSet<OutputRoot>());

    public bool Holds(RecordingMove row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return StartIsNear || WrittenTo.Contains(row.From) || WrittenTo.Contains(row.To);
    }
}

public sealed record DiskLine(
    OutputRoot? Name,
    string? Folder,
    bool InUse,
    DiskState State,
    DiskReason? Reason,
    long FreeBytes,
    long TotalBytes,
    int Recordings,
    long RecordingBytes,
    int RecordingsInFlight,
    DiskMoveSummary? Move);

public sealed record DiskSights(
    IReadOnlyList<RecordingDisk> Rows,
    ConfiguredRoots Configured,
    IReadOnlyList<StorageRootDto> Storage,
    IReadOnlyList<StorageDiskDto> Found,
    IReadOnlySet<string> FoldersTheAppSees,
    IReadOnlyList<DiskTally> Tallies,
    IReadOnlyList<RecordingMove> Moves,
    MoveSurroundings Around,
    ReservedDiskNames Reserved);

public static class DiskListing
{
    public static IReadOnlyList<DiskLine> Of(DiskSights sights)
    {
        ArgumentNullException.ThrowIfNull(sights);

        List<DiskLine> lines = [];
        HashSet<OutputRoot> listed = [];

        foreach (OutputRoot name in ConfiguredIn(sights))
        {
            listed.Add(name);
            lines.AddRange(Configured(name, sights));
        }

        foreach (StorageDiskDto disk in sights.Found)
        {
            RecordingDisk? row = RowOf(disk, sights, listed);

            lines.Add(Found(disk, row, sights));

            if (row is not null)
            {
                listed.Add(row.Name);
            }
        }

        lines.AddRange(sights.Rows
            .Where(row => row.InUse && !listed.Contains(row.Name) && !sights.Reserved.SetsAside(row.Name))
            .Select(row => Absent(row.Name, row, sights)));

        return lines;
    }

    public static DiskLine LineOf(OutputRoot name, DiskSights sights)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(sights);

        return Of(sights).FirstOrDefault(line => name.Equals(line.Name))
            ?? Absent(name, sights.Rows.FirstOrDefault(row => row.Name.Equals(name)), sights);
    }

    public static DiskReason? ReasonOf(string? problem)
        => problem switch
        {
            null => null,
            DiskProblems.NoRoomLeft => DiskReason.NoRoomLeft,
            DiskProblems.NotWritable => DiskReason.NotWritable,
            DiskProblems.Unmeasured => DiskReason.Unmeasured,
            DiskProblems.SharesADisk => DiskReason.SharesADisk,
            DiskProblems.InsideAnotherPlace => DiskReason.InsideAnotherPlace,
            DiskProblems.NameUsedTwice => DiskReason.NameUsedTwice,
            DiskProblems.FolderTaken => DiskReason.FolderTaken,
            DiskProblems.FilesUpTo4GB => DiskReason.FilesUpTo4GB,
            _ => DiskReason.Other,
        };

    private static IReadOnlyList<OutputRoot> ConfiguredIn(DiskSights sights)
        =>
        [
            .. sights.Storage
                .Where(root => root.Folder is null && OutputRoot.IsUsable(root.Name))
                .Select(root => new OutputRoot(root.Name))
                .Append(sights.Configured.ByDefault)
                .Distinct()
                .OrderBy(name => name.Equals(sights.Configured.ByDefault) ? 0 : 1),
        ];

    private static IEnumerable<DiskLine> Configured(OutputRoot name, DiskSights sights)
    {
        RecordingDisk? row = sights.Rows.FirstOrDefault(candidate => candidate.Name.Equals(name));
        bool inUse = sights.Configured.InUse(name, sights.Rows);

        if (StorageRoots.Find(sights.Storage, name.Value) is not { Folder: null } root)
        {
            return inUse ? [Absent(name, row, sights)] : [];
        }

        return [Line(name, null, inUse, ReasonOf(root), root.FreeBytes, root.TotalBytes, sights)];
    }

    private static DiskLine Found(StorageDiskDto disk, RecordingDisk? row, DiskSights sights)
    {
        DiskReason? reason = ReasonOf(disk.Problem) ?? SeenFromThisProcess(disk, sights);

        return Line(
            row?.Name ?? NameOf(disk, sights.Reserved),
            disk.Folder,
            row?.InUse ?? false,
            reason,
            disk.FreeBytes,
            disk.TotalBytes,
            sights);
    }

    private static DiskReason? SeenFromThisProcess(StorageDiskDto disk, DiskSights sights)
    {
        if (sights.Reserved.Holds(disk.Name))
        {
            return DiskReason.NameReserved;
        }

        return sights.FoldersTheAppSees.Contains(disk.Folder) ? null : DiskReason.HiddenFromTheApp;
    }

    private static DiskLine Absent(OutputRoot name, RecordingDisk? row, DiskSights sights)
    {
        bool inUse = sights.Configured.InUse(name, sights.Rows);

        return Counted(
            new DiskLine(
                name,
                row?.Folder?.Value,
                inUse,
                inUse ? DiskState.Missing : DiskState.NotInUse,
                null,
                0,
                0,
                0,
                0,
                0,
                null),
            sights);
    }

    private static DiskLine Line(
        OutputRoot? name,
        string? folder,
        bool inUse,
        DiskReason? reason,
        long freeBytes,
        long totalBytes,
        DiskSights sights)
    {
        DiskState state = inUse ? DiskState.InUse : DiskState.NotInUse;

        if (inUse && reason is not (null or DiskReason.HiddenFromTheApp))
        {
            state = DiskState.NotWritable;
        }

        return Counted(new DiskLine(name, folder, inUse, state, reason, freeBytes, totalBytes, 0, 0, 0, null), sights);
    }

    private static DiskLine Counted(DiskLine line, DiskSights sights)
    {
        if (line.Name is not { } name)
        {
            return line;
        }

        DiskTally? tally = sights.Tallies.FirstOrDefault(counted => counted.Disk.Equals(name));

        return line with
        {
            Recordings = tally?.Recordings ?? 0,
            RecordingBytes = tally?.Bytes ?? 0,
            RecordingsInFlight = tally?.InFlight ?? 0,
            Move = Move(name, sights),
        };
    }

    private static DiskMoveSummary? Move(OutputRoot name, DiskSights sights)
    {
        RecordingMove[] leaving = [.. sights.Moves.Where(row => row.From.Equals(name))];
        RecordingMove[] underWay = [.. leaving.Where(row => row.IsUnderWay)];
        RecordingMove[] failed = [.. leaving.Where(row => row.Step is RecordingMoveStep.Failed)];

        if (underWay.Length is 0 && failed.Length is 0)
        {
            return null;
        }

        DiskMoveState state = DiskMoveState.Ended;

        if (underWay.Length > 0)
        {
            state = underWay.Any(sights.Around.Holds) ? DiskMoveState.WaitingForRecording : DiskMoveState.Moving;
        }

        return new DiskMoveSummary(
            (underWay.FirstOrDefault() ?? failed[^1]).To,
            leaving.Length,
            leaving.Count(row => row.Step is RecordingMoveStep.Done),
            failed.Length,
            state);
    }

    private static RecordingDisk? RowOf(StorageDiskDto disk, DiskSights sights, HashSet<OutputRoot> listed)
    {
        if (NameOf(disk, sights.Reserved) is { } name)
        {
            return sights.Rows.FirstOrDefault(row => row.Name.Equals(name) && !listed.Contains(row.Name));
        }

        return sights.Rows.FirstOrDefault(row => string.Equals(row.Folder?.Value, disk.Folder, StringComparison.Ordinal)
            && !listed.Contains(row.Name)
            && !sights.Reserved.SetsAside(row.Name));
    }

    private static OutputRoot? NameOf(StorageDiskDto disk, ReservedDiskNames reserved)
        => disk.Problem is not DiskProblems.NameUsedTwice && OutputRoot.IsUsable(disk.Name) && !reserved.Holds(disk.Name)
            ? new OutputRoot(disk.Name!)
            : null;

    private static DiskReason? ReasonOf(StorageRootDto root)
    {
        if (root.TotalBytes <= 0)
        {
            return DiskReason.Unmeasured;
        }

        if (root.FreeBytes <= 0)
        {
            return DiskReason.NoRoomLeft;
        }

        return root.Writable ? null : DiskReason.NotWritable;
    }
}

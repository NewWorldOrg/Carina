namespace Carina.Domain.Recordings;

public enum DiskChangeRefusal
{
    NoSuchDisk = 1,

    CannotBeUsed = 2,

    LastOne = 3,
}

public sealed record DiskChange(DiskChangeRefusal? Refusal, IReadOnlyList<RecordingDisk> Rows)
{
    public static DiskChange Made(IReadOnlyList<RecordingDisk> rows) => new(null, rows);

    public static DiskChange Refused(DiskChangeRefusal refusal, IReadOnlyList<RecordingDisk> rows) => new(refusal, rows);
}

public sealed record ConfiguredRoots
{
    public ConfiguredRoots(OutputRoot byDefault, IReadOnlyList<OutputRoot> all)
    {
        ArgumentNullException.ThrowIfNull(byDefault);
        ArgumentNullException.ThrowIfNull(all);

        ByDefault = byDefault;
        All = [.. all.Append(byDefault).Distinct()];
    }

    public OutputRoot ByDefault { get; }

    public IReadOnlyList<OutputRoot> All { get; }

    public bool Holds(OutputRoot name) => All.Contains(name);

    public bool InUse(OutputRoot name, IReadOnlyList<RecordingDisk> rows)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(rows);

        return rows.FirstOrDefault(row => row.Name.Equals(name))?.InUse ?? name.Equals(ByDefault);
    }
}

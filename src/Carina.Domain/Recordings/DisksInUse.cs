namespace Carina.Domain.Recordings;

public sealed record DisksInUse
{
    private DisksInUse(IReadOnlyList<OutputRoot> roots, OutputRoot? pinned, OutputRoot configured)
    {
        Roots = roots;
        Fixed = pinned;
        Configured = configured;
    }

    public IReadOnlyList<OutputRoot> Roots { get; }

    public OutputRoot? Fixed { get; }

    public OutputRoot Configured { get; }

    public static DisksInUse Of(IReadOnlyList<RecordingDisk> rows, OutputRoot configured)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(configured);

        List<OutputRoot> roots = [.. rows.Where(row => row.InUse).Select(row => row.Name)];

        if (!rows.Any(row => row.Name.Equals(configured)))
        {
            roots.Add(configured);
        }

        return new DisksInUse(roots, rows.FirstOrDefault(row => row.InUse && row.Fixed)?.Name, configured);
    }

    public static DisksInUse OnlyTheConfigured(OutputRoot configured)
    {
        ArgumentNullException.ThrowIfNull(configured);

        return new DisksInUse([configured], null, configured);
    }
}

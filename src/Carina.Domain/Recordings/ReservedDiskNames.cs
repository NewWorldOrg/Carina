namespace Carina.Domain.Recordings;

public sealed class ReservedDiskNames
{
    public static readonly ReservedDiskNames None = new([], []);

    private readonly HashSet<OutputRoot> recordedTo;

    private readonly HashSet<string> held;

    public ReservedDiskNames(IEnumerable<OutputRoot> recordedTo, IEnumerable<OutputRoot> keptForOtherPlaces)
    {
        ArgumentNullException.ThrowIfNull(recordedTo);
        ArgumentNullException.ThrowIfNull(keptForOtherPlaces);

        this.recordedTo = [.. recordedTo];
        held = new HashSet<string>(
            this.recordedTo.Concat(keptForOtherPlaces).Select(name => name.Value),
            StringComparer.OrdinalIgnoreCase);
    }

    public bool Holds(OutputRoot name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return held.Contains(name.Value);
    }

    public bool Holds(string? name) => name is not null && held.Contains(name);

    public bool SetsAside(OutputRoot name) => Holds(name) && !recordedTo.Contains(name);
}

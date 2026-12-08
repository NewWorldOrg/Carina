namespace Carina.Domain.Logs;

public sealed record LogStoragePlaces(IReadOnlyList<string> Paths)
{
    public static LogStoragePlaces Of(IEnumerable<string?> places)
    {
        ArgumentNullException.ThrowIfNull(places);

        return new LogStoragePlaces(
        [
            .. places
                .OfType<string>()
                .Where(place => !string.IsNullOrWhiteSpace(place))
                .Distinct(StringComparer.Ordinal),
        ]);
    }
}

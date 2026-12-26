using Carina.Domain.Programmes;

namespace Carina.Domain.Segments;

public sealed class NextProgrammeDomainService(IProgrammeRepository guide, IArchivedProgrammeRepository archive)
{
    public static readonly TimeSpan Within = TimeSpan.FromMinutes(5);

    public async Task<string?> NameAsync(ProgrammeCopy programme, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(programme);

        if (programme.ProgrammeEndsAt is not { } ends)
        {
            return null;
        }

        ProgrammeService[] service = [new(programme.NetworkId.Value, programme.ServiceId.Value)];
        DateTime from = ends - Within;
        DateTime to = ends + Within + TimeSpan.FromTicks(TimeSpan.TicksPerMicrosecond);
        IReadOnlyList<Programme> announced = await guide.ListForServicesAsync(service, from, to, cancellationToken);
        IReadOnlyList<ArchivedProgramme> kept = await archive.ListAsync(service, from, to, cancellationToken);
        (DateTime StartsAt, string Name) next = announced.Select(found => (found.StartsAt, found.Name))
            .Concat(kept.Select(found => (found.StartsAt, found.Name)))
            .Where(found => found.StartsAt > programme.ProgrammeStartsAt && (found.StartsAt - ends).Duration() <= Within)
            .OrderBy(found => (found.StartsAt - ends).Duration())
            .ThenBy(found => found.StartsAt)
            .FirstOrDefault();

        return string.IsNullOrWhiteSpace(next.Name) ? null : next.Name;
    }
}

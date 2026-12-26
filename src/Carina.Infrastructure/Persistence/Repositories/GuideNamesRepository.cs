using Carina.Domain.Programmes;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class GuideNamesRepository(CarinaDbContext context) : IGuideNames
{
    public async Task<IReadOnlyList<string>> StartingWithinAsync(DateTime from, DateTime to, CancellationToken cancellationToken)
        => await context.Set<Programme>()
            .Where(programme => programme.StartsAt >= from && programme.StartsAt <= to)
            .Select(programme => programme.Name)
            .Union(context.Set<ArchivedProgramme>()
                .Where(programme => programme.StartsAt >= from && programme.StartsAt <= to)
                .Select(programme => programme.Name))
            .ToListAsync(cancellationToken);
}

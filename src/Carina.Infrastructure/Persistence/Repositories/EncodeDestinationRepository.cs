using Carina.Domain.Encodings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodeDestinationRepository(CarinaDbContext context) : IEncodeDestinationRepository
{
    public async Task<EncodeDestination?> FindAsync(EncodeDestinationId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return await context.Set<EncodeDestination>()
            .SingleOrDefaultAsync(destination => destination.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<EncodeDestination>> ListAsync(CancellationToken cancellationToken)
        => await context.Set<EncodeDestination>()
            .AsNoTracking()
            .OrderBy(destination => destination.DefinedAt)
            .ThenBy(destination => destination.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(EncodeDestination destination, CancellationToken cancellationToken)
    {
        context.Add(destination);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveAsync(EncodeDestination destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);

        EntityEntry<EncodeDestination>? readEarlier = context.ChangeTracker.Entries<EncodeDestination>()
            .FirstOrDefault(entry => entry.Entity.Id.Equals(destination.Id) && !ReferenceEquals(entry.Entity, destination));

        if (readEarlier is not null)
        {
            readEarlier.State = EntityState.Detached;
        }

        context.Update(destination);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(EncodeDestination destination, CancellationToken cancellationToken)
    {
        context.Remove(destination);

        await context.SaveChangesAsync(cancellationToken);
    }
}

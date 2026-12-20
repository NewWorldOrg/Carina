using Carina.Domain.Encodings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class EncodeProfileRepository(CarinaDbContext context) : IEncodeProfileRepository
{
    public async Task<EncodeProfile?> FindAsync(EncodeProfileId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);

        return await context.Set<EncodeProfile>().SingleOrDefaultAsync(profile => profile.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<EncodeProfile>> ListAsync(CancellationToken cancellationToken)
        => await context.Set<EncodeProfile>()
            .AsNoTracking()
            .OrderBy(profile => profile.DefinedAt)
            .ThenBy(profile => profile.Id)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(EncodeProfile profile, CancellationToken cancellationToken)
    {
        context.Add(profile);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveAsync(EncodeProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        EntityEntry<EncodeProfile>? readEarlier = context.ChangeTracker.Entries<EncodeProfile>()
            .FirstOrDefault(entry => entry.Entity.Id.Equals(profile.Id) && !ReferenceEquals(entry.Entity, profile));

        if (readEarlier is not null)
        {
            readEarlier.State = EntityState.Detached;
        }

        context.Update(profile);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(EncodeProfile profile, CancellationToken cancellationToken)
    {
        context.Remove(profile);

        await context.SaveChangesAsync(cancellationToken);
    }
}

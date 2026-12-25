using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class SegmentModelVersionRepository(CarinaDbContext context) : ISegmentModelVersionRepository
{
    public async Task<SegmentModelVersion> InUseAsync(CancellationToken cancellationToken)
        => await context.Set<SegmentModelVersion>()
               .AsNoTracking()
               .OrderByDescending(version => version.Number)
               .FirstOrDefaultAsync(cancellationToken)
           ?? throw new InvalidOperationException("No version of the model is kept; the migrations keep the first.");

    public async Task<IReadOnlyList<SegmentKind>> EverAnsweredForAsync(CancellationToken cancellationToken)
    {
        List<string> kinds = await context.Database.SqlQuery<string>(
            $"""
            SELECT DISTINCT kind AS "Value"
            FROM segment_model_version
            CROSS JOIN LATERAL jsonb_array_elements_text(model -> 'kinds') AS kind
            """).ToListAsync(cancellationToken);

        return [.. kinds.Select(Enum.Parse<SegmentKind>).Order()];
    }

    public async Task<bool> IsKeptAsync(int number, CancellationToken cancellationToken)
        => await context.Set<SegmentModelVersion>()
            .AsNoTracking()
            .AnyAsync(version => version.Number == number, cancellationToken);

    public async Task<SegmentModelVersion> AddAsync(AdoptedModel? model, DateTime madeAt, CancellationToken cancellationToken)
    {
        SegmentModelVersion inUse = await InUseAsync(cancellationToken);
        SegmentModelVersion added = SegmentModelVersion.Rehydrate(inUse.Number + 1, madeAt, model);

        context.Add(added);
        await context.SaveChangesAsync(cancellationToken);
        context.Entry(added).State = EntityState.Detached;

        return added;
    }
}

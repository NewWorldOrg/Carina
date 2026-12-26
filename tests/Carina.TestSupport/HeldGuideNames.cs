using Carina.Domain.Programmes;

namespace Carina.TestSupport;

public sealed class HeldGuideNames(HeldProgrammes guide, HeldArchive archive) : IGuideNames
{
    public Task<IReadOnlyList<string>> StartingWithinAsync(DateTime from, DateTime to, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<string>>(
        [
            .. guide.Programmes.Select(programme => (programme.StartsAt, programme.Name))
                .Concat(archive.Programmes.Select(programme => (programme.StartsAt, programme.Name)))
                .Where(programme => programme.StartsAt >= from && programme.StartsAt <= to)
                .Select(programme => programme.Name)
                .Distinct(StringComparer.Ordinal),
        ]);
}

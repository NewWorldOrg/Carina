using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class HeldSegmentModelVersions : ISegmentModelVersionRepository
{
    public static readonly DateTime Installed = new(2026, 10, 18, 0, 0, 0, DateTimeKind.Utc);

    private readonly List<SegmentModelVersion> kept = [SegmentModelVersion.Rehydrate(SegmentModelVersion.FirstNumber, Installed)];

    public IReadOnlyList<SegmentModelVersion> Kept => [.. kept];

    public SegmentModelVersion InUse => kept.MaxBy(version => version.Number)!;

    public int Reads { get; private set; }

    public SegmentModelVersion Keep(int number, AdoptedModel? model = null)
    {
        SegmentModelVersion version = SegmentModelVersion.Rehydrate(number, Installed.AddDays(number), model);

        kept.Add(version);

        return version;
    }

    public Task<SegmentModelVersion> InUseAsync(CancellationToken cancellationToken)
    {
        Reads++;

        return Task.FromResult(InUse);
    }

    public Task<IReadOnlyList<SegmentKind>> EverAnsweredForAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<SegmentKind>>([.. kept.SelectMany(version => version.Model?.Kinds ?? []).Distinct().Order()]);

    public Task<bool> IsKeptAsync(int number, CancellationToken cancellationToken) => Task.FromResult(kept.Any(version => version.Number == number));

    public Task<SegmentModelVersion> AddAsync(AdoptedModel? model, DateTime madeAt, CancellationToken cancellationToken)
    {
        SegmentModelVersion added = SegmentModelVersion.Rehydrate(InUse.Number + 1, madeAt, model);

        kept.Add(added);

        return Task.FromResult(added);
    }
}

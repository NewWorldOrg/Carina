namespace Carina.Domain.Segments;

public interface ISegmentModelVersionRepository
{
    Task<SegmentModelVersion> InUseAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<SegmentKind>> EverAnsweredForAsync(CancellationToken cancellationToken);

    Task<bool> IsKeptAsync(int number, CancellationToken cancellationToken);

    Task<SegmentModelVersion> AddAsync(AdoptedModel? model, DateTime madeAt, CancellationToken cancellationToken);
}

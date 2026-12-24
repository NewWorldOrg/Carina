namespace Carina.Domain.Segments;

public interface ISegmentLearningRoundRepository
{
    Task<bool> TakenAsync(DateOnly day, CancellationToken cancellationToken);

    Task<bool> TakeAsync(SegmentLearningRound round, CancellationToken cancellationToken);

    Task<DateTime?> LastReadAsync(CancellationToken cancellationToken);

    Task<LearningFigures?> LatestFiguresAsync(CancellationToken cancellationToken);

    Task<IAsyncDisposable?> HoldAsync(CancellationToken cancellationToken);
}

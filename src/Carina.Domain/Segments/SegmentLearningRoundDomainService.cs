using Carina.Domain.Base;

namespace Carina.Domain.Segments;

public sealed class SegmentLearningRoundDomainService(
    ISegmentLearningRoundRepository rounds,
    ISegmentModelVersionRepository versions,
    ILearningMaterialChanges changes,
    IAtomicWrite writes,
    TimeProvider clock)
{
    public async Task<bool> IsDueAsync(DateOnly day, CancellationToken cancellationToken)
        => !await rounds.TakenAsync(day, cancellationToken);

    public async Task<bool> HasNewsAsync(CancellationToken cancellationToken)
        => SegmentLearningRound.HasNews(
            await rounds.LastReadAsync(cancellationToken),
            await changes.LastChangedAsync(cancellationToken));

    public async Task<SegmentLearningRound> EndAsync(DateOnly day, DateTime takenAt, LearningResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        return await writes.AllOrNothingAsync(token => KeptAsync(day, takenAt, result, token), cancellationToken);
    }

    private async Task<SegmentLearningRound> KeptAsync(DateOnly day, DateTime takenAt, LearningResult result, CancellationToken cancellationToken)
    {
        SegmentModelVersion? made = result.ChangesTheModel
            ? await versions.AddAsync(result.Model, clock.GetUtcNow().UtcDateTime, cancellationToken)
            : null;
        SegmentLearningRound round = SegmentLearningRound.Rehydrate(day, takenAt, result.Outcome, made?.Number, result.Figures);

        return await rounds.TakeAsync(round, cancellationToken)
            ? round
            : throw new InvalidOperationException("The day already keeps a round; the version a second one made is not kept either.");
    }
}

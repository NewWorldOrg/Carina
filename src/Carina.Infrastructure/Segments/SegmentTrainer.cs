using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Segments;

public interface ISegmentTrainer
{
    Task<LearningResult> TrainAsync(AdoptedModel? inUse, Func<CancellationToken, Task<bool>> mayGoOn, CancellationToken cancellationToken);
}

public sealed class SegmentTrainer(
    SegmentDetecting detecting,
    ITrainingWorklist candidates,
    IDetectionWorklist worklist,
    ICatalogRepository catalog,
    ISkipEventRepository skips,
    ISeekEventRepository seeks,
    LowestPriorityScheduler lowest,
    ILogger<SegmentTrainer> logger) : ISegmentTrainer
{
    public async Task<LearningResult> TrainAsync(AdoptedModel? inUse, Func<CancellationToken, Task<bool>> mayGoOn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mayGoOn);

        if (await ReadAsync(mayGoOn, cancellationToken) is not { } read)
        {
            return LearningResult.Stopped;
        }

        SeriesLinks links = SeriesLinks.SharingSound(await catalog.SoundSharersAsync(cancellationToken));
        LearningResult result = await lowest.Run(() => LearningResult.Of(read.Questions, links, inUse), cancellationToken).WaitAsync(cancellationToken);

        return read.LeftOut is 0 ? result : WithRecordingsLeftOut(result, read.LeftOut, inUse);
    }

    private LearningResult WithRecordingsLeftOut(LearningResult result, int leftOut, AdoptedModel? inUse)
    {
        LearningResult ended = result.WithRecordingsLeftOut(inUse);

        if (!ReferenceEquals(ended, result))
        {
            logger.LogWarning(
                "The round of learning would take away what the model in use answers, but {LeftOut} recording(s) could not be read, so the model stays and the round ends as failed.",
                leftOut);
        }

        return ended;
    }

    private async Task<Material?> ReadAsync(Func<CancellationToken, Task<bool>> mayGoOn, CancellationToken cancellationToken)
    {
        IReadOnlyList<RecordingId> chosen = LearningSelection.Choose(await candidates.CandidatesAsync(cancellationToken));
        ILookup<RecordingId, ViewerAction> actions = (await skips.ListAsync(chosen, cancellationToken)).ToLookup(skip => skip.RecordingId, skip => skip.Action());
        ILookup<RecordingId, ViewerSeek> sought = (await seeks.ListAsync(chosen, cancellationToken)).ToLookup(seek => seek.RecordingId, seek => seek.Seek());
        List<ThemeQuestion> questions = [];
        int leftOut = 0;

        foreach (LearningExtraction record in await worklist.RecordsAsync(chosen, cancellationToken))
        {
            IReadOnlyList<ThemeQuestion>? asked = await AskedAsync(record, [.. actions[record.RecordingId]], [.. sought[record.RecordingId]], cancellationToken);
            questions.AddRange(asked ?? []);
            leftOut += asked is null ? 1 : 0;

            if (!await mayGoOn(cancellationToken))
            {
                return null;
            }
        }

        return new Material(questions, leftOut);
    }

    private async Task<IReadOnlyList<ThemeQuestion>?> AskedAsync(
        LearningExtraction record,
        IReadOnlyList<ViewerAction> actions,
        IReadOnlyList<ViewerSeek> sought,
        CancellationToken cancellationToken)
    {
        try
        {
            DetectionInputs inputs = await detecting.GatherAsync(record, cancellationToken);
            SeriesMember member = record.Programme.MemberAs(record.RecordingId);

            return await lowest.Run(() => ThemeQuestions.Of(member, inputs.Evidence, inputs.Context, actions, sought), cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(failure, "Recording {Recording} could not be read for learning; this round learns without it.", record.RecordingId.Wire);

            return null;
        }
    }

    private sealed record Material(IReadOnlyList<ThemeQuestion> Questions, int LeftOut);
}

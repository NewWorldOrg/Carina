using Carina.Api.Common;
using Carina.Domain.Segments;

namespace Carina.Api.Services;

public sealed record SpeechStatus(SpeechModel Chosen, IReadOnlyList<SpeechModelStanding> Models, HearingCounts Counts);

public sealed record SegmentStatus(
    SegmentSettingsStanding Settings,
    SkippableRecordings Skippable,
    ThemeStanding Opening,
    ThemeStanding Ending,
    SpeechStatus Speech);

public sealed class SegmentStatusService(
    IRecordingDetectionRepository detections,
    ISegmentModelVersionRepository versions,
    ISegmentSettingsRepository settings,
    ISegmentLearningRoundRepository rounds,
    SpeechModels models,
    ISpeechModelStandings standings,
    IHearingCounter hearings)
{
    public async Task<ServiceResult<SegmentStatus>> ReadAsync(CancellationToken cancellationToken)
    {
        SegmentSettingsStanding standing = SegmentSettingsStanding.Over(await settings.ReadAsync(cancellationToken));
        AdoptedModel? inUse = (await versions.InUseAsync(cancellationToken)).Model;
        IReadOnlyList<SegmentKind> everAnsweredFor = await versions.EverAnsweredForAsync(cancellationToken);
        LearningFigures? tried = await rounds.LatestFiguresAsync(cancellationToken);

        return ServiceResult<SegmentStatus>.Success(new SegmentStatus(
            standing,
            await detections.CountSkippableAsync(standing.SkipThreshold, cancellationToken),
            ThemeStanding.Of(SegmentKind.Opening, inUse, everAnsweredFor, tried),
            ThemeStanding.Of(SegmentKind.Ending, inUse, everAnsweredFor, tried),
            await SpeechAsync(models.Chosen(standing.SpeechModel), cancellationToken)));
    }

    private async Task<SpeechStatus> SpeechAsync(SpeechModel chosen, CancellationToken cancellationToken)
    {
        IReadOnlyList<SpeechModelStanding> read = standings.Read();
        SpeechModel hearing = standings.InUse?.Model ?? chosen;

        return new SpeechStatus(chosen, read, read.Count is 0 ? HearingCounts.None : await hearings.CountAsync(hearing, cancellationToken));
    }
}

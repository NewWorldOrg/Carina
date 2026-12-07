using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.Segments;

namespace Carina.Api.Services;

public sealed class SegmentSettingsService(
    ISegmentSettingsRepository rows,
    IAtomicWrite writes,
    TimeProvider clock,
    ILogger<SegmentSettingsService> logger)
{
    private const string SkipThresholdExpected =
        "skipThreshold: expected how likely a stretch is before a button offers to skip it, from 0.50 to 0.99.";

    public async Task<ServiceResult<SegmentSettingsStanding>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<SegmentSettingsStanding>.Success(await StandingAsync(cancellationToken));

    public async Task<ServiceResult<SegmentSettingsStanding>> ChangeAsync(double? skipThreshold, CancellationToken cancellationToken)
    {
        if (skipThreshold is not double asked || SegmentSettingsStanding.SkipThresholdOf(asked) is not double threshold)
        {
            return ServiceResult<SegmentSettingsStanding>.Failure(SkipThresholdExpected);
        }

        bool written = false;
        SegmentSettingsStanding changed = await writes.AllOrNothingAsync(
            async token =>
            {
                await rows.TakeTurnAsync(token);

                SegmentSettingsStanding standing = await StandingAsync(token);

                if (standing.Set(threshold, clock.GetUtcNow().UtcDateTime) is not { } set)
                {
                    written = false;

                    return standing;
                }

                await rows.SaveAsync(set, token);
                written = true;

                return SegmentSettingsStanding.Over(set);
            },
            cancellationToken);

        if (written)
        {
            logger.LogInformation(
                "How likely a stretch is before a button offers to skip it was set to {Threshold} by request.",
                changed.SkipThreshold);
        }

        return ServiceResult<SegmentSettingsStanding>.Success(changed);
    }

    private async Task<SegmentSettingsStanding> StandingAsync(CancellationToken cancellationToken)
        => SegmentSettingsStanding.Over(await rows.ReadAsync(cancellationToken));
}

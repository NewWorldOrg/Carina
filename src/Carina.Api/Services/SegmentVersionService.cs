using Carina.Api.Common;
using Carina.Domain.Segments;

namespace Carina.Api.Services;

public enum SegmentVersionFailure
{
    Unreadable = 1,

    NoSuchVersion = 3,
}

public sealed class SegmentVersionService(
    ISegmentModelVersionRepository versions,
    TimeProvider clock,
    ILogger<SegmentVersionService> logger)
{
    public async Task<ServiceResult<SegmentModelVersion, SegmentVersionFailure>> ChooseAsync(
        int? number,
        bool? byHand,
        CancellationToken cancellationToken)
    {
        if (Change(number, byHand) is not { } change)
        {
            return ServiceResult<SegmentModelVersion, SegmentVersionFailure>.Failure(
                "number: expected the number of the version to choose by hand, or byHand: false to leave the choice to learning again; "
                + "a change names one of the two, not both.",
                SegmentVersionFailure.Unreadable);
        }

        if (await versions.ChangeAsync(change, clock.GetUtcNow().UtcDateTime, cancellationToken) is not { } active)
        {
            return ServiceResult<SegmentModelVersion, SegmentVersionFailure>.Failure(
                "No version of the model has that number.",
                SegmentVersionFailure.NoSuchVersion);
        }

        if (change.ByHand)
        {
            logger.LogInformation("Version {Version} of the model was chosen by hand and is in use.", active.Number);
        }
        else
        {
            logger.LogInformation(
                "The choice of the model's version was left to learning again by request; version {Version} stays in use.",
                active.Number);
        }

        return ServiceResult<SegmentModelVersion, SegmentVersionFailure>.Success(active);
    }

    private static SegmentVersionChange? Change(int? number, bool? byHand)
        => (number, byHand) switch
        {
            (int chosen, null) => SegmentVersionChange.ChosenByHand(chosen),
            (null, false) => SegmentVersionChange.LeftToLearning,
            _ => null,
        };
}

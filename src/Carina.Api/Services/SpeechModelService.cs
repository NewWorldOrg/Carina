using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

namespace Carina.Api.Services;

public sealed class SpeechModelService(
    ISegmentSettingsRepository rows,
    SpeechModelDomainService decisions,
    SpeechModels models,
    IAtomicWrite writes,
    SpeechModelBoard board,
    ILogger<SpeechModelService> logger)
{
    public ServiceResult<SpeechModelStanding, SpeechModelRefusal> Ask(string id)
    {
        if (models.Find(new SpeechModelId(id)) is not { } model)
        {
            return Refused(id, SpeechModelRefusal.NoSuchModel);
        }

        SpeechModelState before = board.Of(model).State;
        SpeechModelStanding standing = board.Ask(model);

        if (standing.State != before)
        {
            logger.LogInformation("The speech model {Model} was asked for by request.", id);
        }

        return ServiceResult<SpeechModelStanding, SpeechModelRefusal>.Success(standing);
    }

    public ServiceResult<SpeechModelStanding, SpeechModelRefusal> CallOff(string id)
    {
        if (models.Find(new SpeechModelId(id)) is not { } model)
        {
            return Refused(id, SpeechModelRefusal.NoSuchModel);
        }

        SpeechModelState before = board.Of(model).State;
        SpeechModelStanding standing = board.CallOff(model);

        if (standing.State != before)
        {
            logger.LogInformation("The download of the speech model {Model} was called off by request.", id);
        }

        return ServiceResult<SpeechModelStanding, SpeechModelRefusal>.Success(standing);
    }

    public async Task<ServiceResult<SpeechModelStanding, SpeechModelRefusal>> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        if (models.Find(new SpeechModelId(id)) is not { } model)
        {
            return Refused(id, SpeechModelRefusal.NoSuchModel);
        }

        SpeechModelState before = board.Of(model).State;

        if (await writes.AllOrNothingAsync(token => DeleteAsync(model, token), cancellationToken) is { } refusal)
        {
            return Refused(id, refusal);
        }

        SpeechModelStanding standing = board.Of(model);

        if (standing.State != before)
        {
            logger.LogInformation("The speech model {Model} was deleted by request.", id);
        }

        return ServiceResult<SpeechModelStanding, SpeechModelRefusal>.Success(standing);
    }

    private async Task<SpeechModelRefusal?> DeleteAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        await rows.TakeTurnAsync(cancellationToken);

        return await decisions.WhyNotDeletedAsync(model, models, cancellationToken) ?? board.Delete(model);
    }

    private static ServiceResult<SpeechModelStanding, SpeechModelRefusal> Refused(string id, SpeechModelRefusal refusal)
        => ServiceResult<SpeechModelStanding, SpeechModelRefusal>.Failure(WhyRefused(id, refusal), refusal);

    private static string WhyRefused(string id, SpeechModelRefusal refusal) => refusal switch
    {
        SpeechModelRefusal.NoSuchModel => "No speech model has that id.",
        SpeechModelRefusal.NotReady => $"{id} cannot be chosen before it is downloaded and checked.",
        SpeechModelRefusal.Chosen => $"{id} is the speech model chosen, so its files are kept.",
        SpeechModelRefusal.InUse => $"{id} is the speech model in use, so its files are kept.",
        SpeechModelRefusal.Downloading => $"{id} is being downloaded; its download has to be called off first.",
        SpeechModelRefusal.Waiting => $"{id} waits to be downloaded; its download has to be called off first.",
        _ => $"A file of {id} could not be deleted.",
    };
}

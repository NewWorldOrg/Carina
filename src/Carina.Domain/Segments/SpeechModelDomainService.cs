namespace Carina.Domain.Segments;

public sealed class SpeechModelDomainService(ISegmentSettingsRepository rows, ISpeechModelStandings standings)
{
    public async Task<SpeechModelRefusal?> WhyNotChosenAsync(SpeechModel model, SpeechModels models, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(models);

        SpeechModel chosen = await ChosenAsync(models, cancellationToken);

        return model == chosen || standings.Of(model, chosen).CanBeChosen ? null : SpeechModelRefusal.NotReady;
    }

    public async Task<SpeechModelRefusal?> WhyNotDeletedAsync(SpeechModel model, SpeechModels models, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(models);

        SpeechModel chosen = await ChosenAsync(models, cancellationToken);

        return standings.Of(model, chosen).State switch
        {
            _ when model == chosen => SpeechModelRefusal.Chosen,
            SpeechModelState.InUse => SpeechModelRefusal.InUse,
            SpeechModelState.Downloading => SpeechModelRefusal.Downloading,
            SpeechModelState.Waiting => SpeechModelRefusal.Waiting,
            _ => null,
        };
    }

    private async Task<SpeechModel> ChosenAsync(SpeechModels models, CancellationToken cancellationToken)
        => models.Chosen((await rows.ReadAsync(cancellationToken))?.SpeechModel);
}

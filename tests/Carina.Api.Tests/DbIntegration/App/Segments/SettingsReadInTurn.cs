using Carina.Domain.Segments;

namespace Carina.Api.Tests.DbIntegration.App.Segments;

internal sealed class SettingsReadInTurn(ISegmentSettingsRepository held, Func<Task> onRead) : ISegmentSettingsRepository
{
    private bool hasTurn;

    public async Task TakeTurnAsync(CancellationToken cancellationToken)
    {
        await held.TakeTurnAsync(cancellationToken);
        hasTurn = true;
    }

    public async Task<SegmentSettings?> ReadAsync(CancellationToken cancellationToken)
    {
        SegmentSettings? read = await held.ReadAsync(cancellationToken);

        if (hasTurn)
        {
            await onRead();
        }

        return read;
    }

    public Task SaveAsync(SegmentSettings settings, CancellationToken cancellationToken) => held.SaveAsync(settings, cancellationToken);
}

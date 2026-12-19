using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeQueueTurn(
    EncodeSettings settings,
    ITranscodeBudget transcoders,
    IMachineCapabilityReader machine,
    MachineSettings programmes,
    IServiceScopeFactory scopes)
{
    public async Task<bool> YieldsToAViewerAsync(CancellationToken cancellationToken)
    {
        MachineCapabilities can = await machine.ReadAsync(cancellationToken);

        if (!can.CardIsUsable || transcoders.Running is 0)
        {
            return false;
        }

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        EncodeAutoRunStanding standing = await scope.ServiceProvider
            .GetRequiredService<IEncodeAutoRunReader>()
            .ReadAsync(cancellationToken);

        return EncodeQueues.YieldsToAViewer(standing.Asks(settings.Prefer, programmes), can.CardIsUsable, transcoders.Running);
    }
}

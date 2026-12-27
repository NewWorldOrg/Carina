using Carina.Domain.Segments;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Segments;

public sealed class SpareTimeTurn(IServiceScopeFactory scopes, TimeSpan betweenLooks, TimeProvider clock)
{
    public async Task<SpareTimeVerdict> JudgeAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        DateTime now = clock.GetUtcNow().UtcDateTime;

        return SpareTime.Judge(await scope.ServiceProvider.GetRequiredService<IOccupancyReader>().ReadAsync(now, cancellationToken), now);
    }

    public async Task<(SpareTimeVerdict Verdict, T? Made)> TakeAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(work);

        SpareTimeVerdict verdict = await JudgeAsync(cancellationToken);

        if (verdict is not SpareTimeVerdict.Spare)
        {
            return (verdict, null);
        }

        using CancellationTokenSource stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<T> working = work(stopping.Token);

        try
        {
            return await WatchAsync(working, cancellationToken);
        }
        finally
        {
            await stopping.CancelAsync();
            await ((Task)working).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<(SpareTimeVerdict Verdict, T? Made)> WatchAsync<T>(Task<T> working, CancellationToken cancellationToken)
        where T : class
    {
        while (await Task.WhenAny(working, Task.Delay(betweenLooks, clock, cancellationToken)) != working)
        {
            SpareTimeVerdict verdict = await JudgeAsync(cancellationToken);

            if (verdict is SpareTimeVerdict.Recording or SpareTimeVerdict.Watching)
            {
                return (verdict, null);
            }
        }

        return (SpareTimeVerdict.Spare, await working);
    }
}

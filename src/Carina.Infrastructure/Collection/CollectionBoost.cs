using Carina.Domain.Channels;
using Carina.Domain.Programmes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Collection;

public sealed record BoostStarted(Guid BoostId, int Streams);

public sealed class CollectionBoost(
    IServiceScopeFactory scopes,
    CollectionSettings settings,
    TimeProvider clock,
    ILogger<CollectionBoost> logger) : IDisposable
{
    private readonly Lock gate = new();

    private Guid? running;
    private DateTime? lastFinishedAt;
    private CancellationTokenSource? walking;
    private Task? walk;

    public BoostVerdict MayStart()
    {
        lock (gate)
        {
            return BoostGuard.Of(
                running,
                lastFinishedAt,
                clock.GetUtcNow().UtcDateTime,
                settings.BetweenBoosts);
        }
    }

    public async Task<BoostStarted?> StartAsync(
        Func<BroadcastStream, bool> wanted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);

        Guid boostId = Guid.NewGuid();

        lock (gate)
        {
            if (!MayStartUnderGate())
            {
                return null;
            }

            running = boostId;
        }

        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            IReadOnlyList<BroadcastStream> offered = await scope.ServiceProvider
                .GetRequiredService<IBroadcastStreamDirectory>()
                .ListAsync(cancellationToken);
            BroadcastStream[] asked = [.. offered.Where(wanted)];

            if (asked.Length == 0)
            {
                Finish();

                return new BoostStarted(boostId, 0);
            }

            CancellationTokenSource deadline = new(settings.LongestBoost, clock);

            logger.LogInformation(
                "Boost {BoostId} started over {Streams} stream(s); it stops after {Limit} at the latest.",
                boostId,
                asked.Length,
                settings.LongestBoost);

            walking = deadline;
            walk = Task.Run(() => WalkAsync(boostId, asked, deadline), CancellationToken.None);

            return new BoostStarted(boostId, asked.Length);
        }
        catch (Exception)
        {
            Finish();

            throw;
        }
    }

    public Task Settled => walk ?? Task.CompletedTask;

    public void Dispose()
    {
        walking?.Dispose();
        walking = null;
    }

    private async Task WalkAsync(Guid boostId, IReadOnlyList<BroadcastStream> asked, CancellationTokenSource deadline)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            RoundResult walked = await scope.ServiceProvider
                .GetRequiredService<CollectionRound>()
                .WalkAsync(asked, CancellationToken.None, deadline.Token, hurried: true);

            logger.LogInformation(
                "Boost {BoostId} tried {Visited} of {Asked} stream(s): {Gathered} gave a guide, {Short} came back "
                + "short, {Interrupted} broke off or could not be started, {TurnedAway} found every tuner busy and "
                + "{NotTried} were not tried.",
                boostId,
                walked.Visited,
                asked.Count,
                walked.Gathered,
                walked.CameBackShort,
                walked.Interrupted,
                walked.TurnedAway,
                Math.Max(0, asked.Count - walked.Visited - walked.TurnedAway));
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            logger.LogWarning(
                "Boost {BoostId} ran out of its {Limit} and stopped; the streams it did not reach wait for a sweep.",
                boostId,
                settings.LongestBoost);
        }
        catch (Exception failure)
        {
            logger.LogError(failure, "Boost {BoostId} failed and stopped; the streams it did not reach wait for a sweep.", boostId);
        }
        finally
        {
            deadline.Dispose();
            Finish();
        }
    }

    private bool MayStartUnderGate()
        => BoostGuard.Of(
            running,
            lastFinishedAt,
            clock.GetUtcNow().UtcDateTime,
            settings.BetweenBoosts).IsAllowed;

    private void Finish()
    {
        lock (gate)
        {
            running = null;
            lastFinishedAt = clock.GetUtcNow().UtcDateTime;
        }
    }
}

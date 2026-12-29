using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Collection;

[Trait("Category", "Unit")]
public sealed class CollectionBoostTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task AWalkingBoostNamesItselfWhenAnotherIsAskedFor()
    {
        var held = new HoldingStreams([Stream()]);
        await using ServiceProvider provider = Provider(held);
        using var boost = new CollectionBoost(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new CollectionSettings(),
            TimeProvider.System,
            NullLogger<CollectionBoost>.Instance);

        Task<BoostStarted?> starting = boost.StartAsync(_ => true, Cancel);

        await held.Listed;

        BoostVerdict verdict = boost.MayStart();

        Assert.Equal(BoostRefusal.OneIsAlreadyRunning, verdict.Refusal);
        Assert.NotNull(verdict.RunningId);
        Assert.Null(await boost.StartAsync(_ => true, Cancel));

        held.Release();
        await starting;
    }

    [Fact]
    public async Task ABoostThatMatchesNothingIsNotStartedAndLeavesTheGuardClosedOnlyByCooldown()
    {
        var held = new HoldingStreams([Stream()]);
        await using ServiceProvider provider = Provider(held);
        using var boost = new CollectionBoost(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new CollectionSettings(),
            TimeProvider.System,
            NullLogger<CollectionBoost>.Instance);

        held.Release();

        BoostStarted? started = await boost.StartAsync(_ => false, Cancel);

        Assert.NotNull(started);
        Assert.Equal(0, started.Streams);
        Assert.Equal(BoostRefusal.TooSoonAfterTheLastOne, boost.MayStart().Refusal);
    }

    [Fact(DisplayName = "a boost that starts a walk says so once as a milestone, with its id, how many streams it was asked for and its limit, before anything the walk says")]
    public async Task ABoostThatStartsAWalkSaysSo()
    {
        var held = new HoldingStreams([Stream()]);
        var lines = new WrittenLines();
        var settings = new CollectionSettings { BetweenBoosts = TimeSpan.Zero };
        await using ServiceProvider provider = Provider(held);
        using var boost = new CollectionBoost(
            provider.GetRequiredService<IServiceScopeFactory>(),
            settings,
            TimeProvider.System,
            lines.For<CollectionBoost>());

        held.Release();

        BoostStarted? started = await boost.StartAsync(_ => true, Cancel);

        await boost.Settled;

        WrittenLine began = lines.Kept[0];

        Assert.Equal(LogLevel.Information, began.Level);
        Assert.Null(began.Thrown);
        Assert.Contains("started over", began.Text, StringComparison.Ordinal);
        Assert.Equal(started!.BoostId, began.Value("BoostId"));
        Assert.Equal(1, began.Value("Streams"));
        Assert.Equal(settings.LongestBoost, began.Value("Limit"));
        Assert.Single(lines.Saying("started over"));
    }

    [Fact(DisplayName = "a boost that matches nothing walks nothing and says nothing")]
    public async Task ABoostThatMatchesNothingSaysNothing()
    {
        var held = new HoldingStreams([Stream()]);
        var lines = new WrittenLines();
        await using ServiceProvider provider = Provider(held);
        using var boost = new CollectionBoost(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new CollectionSettings(),
            TimeProvider.System,
            lines.For<CollectionBoost>());

        held.Release();

        await boost.StartAsync(_ => false, Cancel);

        Assert.Empty(lines.Kept);
    }

    [Fact(DisplayName = "a boost that fails is one error with the exception and the boost's id, and the next one may start")]
    public async Task ABoostThatFailsIsOneErrorWithTheException()
    {
        var held = new HoldingStreams([Stream()]);
        var lines = new WrittenLines();
        await using ServiceProvider provider = Provider(held);
        using var boost = new CollectionBoost(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new CollectionSettings { BetweenBoosts = TimeSpan.Zero },
            TimeProvider.System,
            lines.For<CollectionBoost>());

        held.Release();

        BoostStarted? started = await boost.StartAsync(_ => true, Cancel);

        await boost.Settled;

        WrittenLine failed = Assert.Single(lines.At(LogLevel.Warning, LogLevel.Error, LogLevel.Critical));

        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.StartsWith("Boost ", failed.Text, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(failed.Thrown);
        Assert.Equal(started!.BoostId, failed.Value("BoostId"));
        Assert.True(boost.MayStart().IsAllowed);
    }

    [Fact(DisplayName = "a boost that runs out of its time is a warning that names the limit, without an exception")]
    public async Task ABoostThatRunsOutOfItsTimeIsAWarningThatNamesTheLimit()
    {
        var held = new HoldingStreams([Stream()]);
        var lines = new WrittenLines();
        var settings = new CollectionSettings { LongestBoost = TimeSpan.FromMinutes(5) };
        var clock = new HandTurnedClock();
        await using ServiceProvider provider = Provider(held, services => services.AddScoped<CollectionRound>(_ =>
        {
            clock.Turn(settings.LongestBoost);

            throw new OperationCanceledException();
        }));
        using var boost = new CollectionBoost(
            provider.GetRequiredService<IServiceScopeFactory>(),
            settings,
            clock,
            lines.For<CollectionBoost>());

        held.Release();

        BoostStarted? started = await boost.StartAsync(_ => true, Cancel);

        await boost.Settled;

        WrittenLine ranOut = Assert.Single(lines.At(LogLevel.Warning, LogLevel.Error, LogLevel.Critical));

        Assert.Equal(LogLevel.Warning, ranOut.Level);
        Assert.Null(ranOut.Thrown);
        Assert.Equal(started!.BoostId, ranOut.Value("BoostId"));
        Assert.Equal(settings.LongestBoost, ranOut.Value("Limit"));
    }

    private static ServiceProvider Provider(HoldingStreams held, Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddScoped<IBroadcastStreamDirectory>(_ => held);
        more?.Invoke(services);

        return services.BuildServiceProvider();
    }

    private static BroadcastStream Stream()
        => new(
            new NetworkId(4),
            new TransportStreamId(32_736),
            TuningParameters.Terrestrial(22),
            [new ServiceId(1049)]);
}

internal sealed class HoldingStreams(IReadOnlyList<BroadcastStream> streams) : IBroadcastStreamDirectory
{
    private readonly SemaphoreSlim listed = new(0);
    private readonly SemaphoreSlim allowed = new(0);

    public Task Listed => listed.WaitAsync(TimeSpan.FromSeconds(20));

    public void Release() => allowed.Release(1_000);

    public async Task<IReadOnlyList<BroadcastStream>> ListAsync(CancellationToken cancellationToken)
    {
        listed.Release();

        await allowed.WaitAsync(cancellationToken);

        return streams;
    }

    public Task<IReadOnlyList<IntendedStream>> ListIntendedAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<IntendedStream>>([]);
}

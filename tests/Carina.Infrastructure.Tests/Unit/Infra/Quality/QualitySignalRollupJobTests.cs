using Carina.Domain.Channels;
using Carina.Domain.Quality;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Quality;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Clocks;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Quality;

[Trait("Category", "Unit")]
public sealed class QualitySignalRollupJobTests
{
    private static readonly DateTime Noon = new(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public async Task WhatARollupWroteIsWrittenOnlyForDebuggingSoThatItDoesNotBuryTheMilestones()
    {
        var log = new WrittenLines();
        HeldQualitySignalSamples samples = new();
        HeldCandidates candidates = new();

        samples.Samples.Add(Sample(Noon.AddHours(-1)));

        await using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IQualitySignalSampleRepository>(samples)
            .AddSingleton<IQualitySignalRollupRepository>(new HeldQualitySignalRollups())
            .AddSingleton(new QualitySignalSettings())
            .AddSingleton<TimeProvider>(new StoppedClock(Noon))
            .AddSingleton<ICandidateChannelRepository>(candidates)
            .AddSingleton<IBroadcastStreamDirectory>(new BroadcastStreamDomainService(candidates))
            .AddSingleton<IQualitySignalReader>(new HeldQualitySignals())
            .AddScoped<QualitySignalRollupRound>()
            .AddScoped<CandidateScoreRound>()
            .BuildServiceProvider();
        using var job = new QualitySignalRollupJob(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new QualitySignalSettings(),
            new HurriedClock(),
            log.For<QualitySignalRollupJob>());

        await job.StartAsync(Cancel);
        await Eventually.Happens(
            () => log.Saying("candidate channel(s)").Count >= 1,
            "the round after the first wait never finished");
        await job.StopAsync(Cancel);

        WrittenLine rolled = log.Saying("A signal rollup wrote")[0];

        Assert.Equal(LogLevel.Debug, rolled.Level);
        Assert.Equal(2, rolled.Value("Rolled"));
        Assert.Empty(log.Kept);
    }

    private static QualitySignalSample Sample(DateTime at)
        => QualitySignalSample.Rehydrate(
            "instance-a",
            SessionId.Parse("live-1"),
            at,
            SessionPurpose.Live,
            new TunerDeviceId("adapter3.frontend0"),
            new NetworkId(32736),
            new ServiceId(1024),
            SignalSample.WithLock(at, 30000, at));
}

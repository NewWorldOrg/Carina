using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityJobTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan BeforeFirstLook = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(30);

    private static readonly OutputRoot Encodes = new("encodes");

    private readonly TempTree shelf = new();

    private readonly HandTurnedClock clock = new(Noon);

    private readonly HeldEncodeQualityMeasurements measurements = new();

    private readonly HeldEncodeProfiles profiles = new();

    private readonly ScriptedQualityProgramme programme = new();

    private Busyness busy = new(true, false, null);

    public void Dispose() => shelf.Dispose();

    [Fact(DisplayName = "what a measurement left behind when the process last stopped is removed as the job starts, before its first look")]
    public async Task WhatAMeasurementLeftBehindIsRemovedAsTheJobStarts()
    {
        string left = EncodeFileName.Measuring(EncodeMeasuringPart.Sample, 1).Value;
        shelf.Holding(left, 10).Holding("kept.mp4", 10);

        using EncodeQualityJob job = Job();
        await job.StartAsync(Cancel);
        await WaitingAgain("the loop never settled into its first wait");
        await job.StopAsync(Cancel);

        Assert.False(File.Exists(shelf.Under(left)));
        Assert.True(File.Exists(shelf.Under("kept.mp4")));
        Assert.Empty(programme.Ran);
    }

    [Fact(DisplayName = "the loop waits while the machine is busy and measures at the first look after it falls idle")]
    public async Task TheLoopMeasuresAtTheFirstLookAfterTheMachineFallsIdle()
    {
        using EncodeQualityJob job = Job();
        await job.StartAsync(Cancel);
        await WaitingAgain("the loop never settled into its first wait");

        clock.Turn(BeforeFirstLook);
        await WaitingAgain("the loop never came back from the look at a busy machine");

        Assert.Empty(programme.Ran);
        Assert.Empty(measurements.Measurements);

        busy = new Busyness(false, false, null);
        clock.Turn(BetweenLooks);
        await Eventually.Happens(() => measurements.Measurements.Count is 1, "the idle machine was never measured");
        await WaitingAgain("the loop never came back from the look that measured");

        clock.Turn(BetweenLooks);
        await WaitingAgain("the loop never came back from the look after that");
        await job.StopAsync(Cancel);

        Assert.Equal(EncodeQualityOutcome.Measured, Assert.Single(measurements.Measurements).Outcome);
        Assert.Single(profiles.Profiles);
    }

    private Task WaitingAgain(string what) => Eventually.Happens(() => clock.Pending is 1, what);

    private EncodeQualityJob Job()
    {
        var settings = new EncodeSettings
        {
            OutputRoots = [new StorageRootPath(Encodes, shelf.Root)],
            Prefer = EncodeEncoder.Nvenc,
            BeforeFirstLook = BeforeFirstLook,
            BetweenLooks = BetweenLooks,
        };
        var machine = new MachineSettings { Cores = 8, Card = CardKind.Nvenc };
        var services = new ServiceCollection();
        services.AddScoped<IEncodeQualityMeasurementRepository>(_ => measurements);
        services.AddScoped<IEncodeProfileRepository>(_ => profiles);
        services.AddSingleton<IEncodeDestinationRepository>(new HeldEncodeDestinations());
        services.AddSingleton<IEncodeAutoRunRepository>(new HeldEncodeAutoRun());
        services.AddSingleton<IEncodeJobRepository>(new HeldEncodeJobs());
        services.AddScoped<IEncodeAutoRunReader>(_ => new StandingEncodeAutoRun());
        services.AddScoped<IAtomicWrite>(_ => new UnguardedWrites());
        services.AddScoped<IMachineCapabilityReader>(_ => new AskedMachine
        {
            Can = MachineCapabilities.Of(
                CardStanding.Usable,
                [Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard],
                string.Empty),
        });
        services.AddScoped<IBusynessReader>(_ => new HeldBusyness(() => busy));
        services.AddScoped<IEncodeQualitySamples>(_ => new OneQualitySource(new EncodeQualitySource("/rec/a.ts", new ServiceId(1024))));
        services.AddSingleton<IQualityProgramme>(programme);
        services.AddSingleton(machine);
        services.AddSingleton(settings);
        services.AddSingleton(new EncodePlaces(new OutputRootMounts(new IntegritySettings()), settings));
        services.AddSingleton<EncodeQualityInHand>();
        services.AddSingleton<EncodeQualityRoom>();
        services.AddSingleton<TimeProvider>(clock);
        services.AddLogging();
        services.AddScoped<EncodeSetDomainService>();
        services.AddScoped<EncodeQualityDomainService>();
        services.AddScoped<EncodeSetGroundReader>();
        services.AddScoped<EncodeQualityMeasurer>();
        services.AddScoped<EncodeQualityRound>();

        ServiceProvider built = services.BuildServiceProvider();

        return new EncodeQualityJob(
            built.GetRequiredService<IServiceScopeFactory>(),
            settings,
            built.GetRequiredService<EncodeQualityRoom>(),
            clock,
            NullLogger<EncodeQualityJob>.Instance);
    }
}

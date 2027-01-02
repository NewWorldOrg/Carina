using Carina.Domain.Driver;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Persistence.Repositories;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Carina.Infrastructure.Recordings;

public static class RecordingServices
{
    public static IServiceCollection AddCarinaRecording(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IRecordingRepository, RecordingRepository>();
        services.AddScoped<IRecordingDirectory, RecordingDirectory>();
        services.AddScoped<IRecordingDiskRepository, RecordingDiskRepository>();
        services.AddScoped<RecordingDiskDomainService>();
        services.AddScoped<IRecordingMoveRepository, RecordingMoveRepository>();
        services.AddScoped<RecordingMoveDomainService>();
        services.TryAddSingleton(RecordingMoveSettings.Default);
        services.TryAddSingleton<RecordingMoveMemory>();
        services.AddScoped<RecordingMoveRound>();
        services.AddScoped<MoveTargets>();
        services.AddScoped<RecordingDiskBoard>();
        services.AddScoped<IRecordingTitles, InFlightRecordingTitles>();
        services.AddScoped<ProgrammeEndDomainService>();
        services.AddScoped<RecordingSettlementDomainService>();
        services.TryAddSingleton<IRecordingDisposals, RecordingDisposals>();
        services.AddScoped<RecordingDisposalDomainService>();
        services.AddScoped<IBusynessReader, BusynessReader>();
        services.AddScoped<ProgramExtensionFollower>();
        services.TryAddSingleton<EndsAlreadyAsked>();
        services.TryAddSingleton<TroublesAlreadyTold>();
        services.AddScoped<RecordingRefusalReporter>();
        services.TryAddSingleton<RetryPolicy>(provider =>
            provider.GetRequiredService<IOptions<RecordingRetryOptions>>().Value.Read());
        services.AddScoped<RecordingRetries>();
        services.AddScoped<RecordingRound>();
        services.TryAddSingleton(RecordingWatchSettings.Default);
        services.TryAddSingleton<RecordingProgressSettings>(provider =>
            provider.GetRequiredService<IOptions<RecordingProgressOptions>>().Value.Read());
        services.TryAddSingleton<ReservedDiskNames>(provider => PlacesOfThisProcess.Names(
            provider.GetRequiredService<IntegritySettings>(),
            provider.GetRequiredService<RecordingSettings>(),
            provider.GetRequiredService<EncodeSettings>()));
        services.TryAddSingleton<KnownRecordingDisks>();
        services.TryAddSingleton<IDiskAnswerHook>(provider => provider.GetRequiredService<KnownRecordingDisks>());
        services.TryAddSingleton<FoundDiskMounts>();
        services.TryAddSingleton<IOutputRootMounts, OutputRootMounts>();
        services.TryAddSingleton<BoundedDiskReads>();
        services.TryAddSingleton<IDiskFolderSight, LocalDiskFolderSight>();
        services.TryAddSingleton<DisksInSight>();
        services.TryAddSingleton<IRecordingFileWeigher, LocalRecordingFileWeigher>();
        services.TryAddSingleton<IRecordingFileEraser, DriverRecordingFileEraser>();
        services.AddSingleton<RecordingStreamSupervisor>();
        services.AddHostedService<RecordingTickJob>();
        services.AddHostedService<RecordingMoveJob>();
        services.AddHostedService<RecordingStreamJob>();

        return services;
    }

    public static IEnumerable<string> WhereRecordingsAreMounted(this IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return provider.GetRequiredService<IOutputRootMounts>().All().Select(mounted => mounted.Path);
    }
}

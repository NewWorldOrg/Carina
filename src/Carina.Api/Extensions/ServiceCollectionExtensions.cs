using System.Net;

using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Events;
using Carina.Api.Live;
using Carina.Api.Playback;
using Carina.Api.Services;
using Carina.Domain.Logs;
using Carina.Domain.Notifications;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.DataBroadcast;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders;

namespace Carina.Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHostedService<ProcessRecord>();
        services.AddSingleton<SignInRecord>();
        services.AddScoped<StoredPasswordHashRemake>();
        services.AddScoped<LocalAccountService>();
        services.AddScoped<AuthSessionService>();
        services.AddScoped<OidcLoginService>();
        services.AddScoped<OidcConfigService>();
        services.AddScoped<HealthService>();
        services.AddScoped<VersionService>();
        services.AddScoped<DriverStatusService>();
        services.AddScoped<DriverRestartService>();
        services.AddScoped<TunerLedgerService>();
        services.AddScoped<DriverCardReaderService>();
        services.AddScoped<TunerHealthService>();
        services.AddScoped<ScanService>();
        services.AddScoped<ChannelCatalogService>();
        services.AddScoped<CollectionStatusService>();
        services.AddScoped<CollectionBoostService>();
        services.AddScoped<EpgRebuildService>();
        services.AddScoped<ProgrammeGuideService>();
        services.AddScoped<ProgrammeFeedService>();
        services.AddSingleton<ProgrammeFeedReaders>();
        services.AddSingleton<EventStreamRecord>();
        services.AddSingleton<PlaybackRecord>();
        services.AddScoped<ArchiveService>();
        services.AddScoped<ReservationService>();
        services.AddScoped<RuleService>();
        services.AddSingleton(new RecordingDeletions());
        services.AddScoped<RecordingService>();
        services.AddSingleton(new FindingDisposals());
        services.AddScoped<IntegrityService>();
        services.AddScoped<PlaybackService>();
        services.AddScoped<SourcePlacement>();
        services.AddScoped<CaptionService>();
        services.AddScoped<PlaybackChapterService>();
        services.AddScoped<RecordingSegmentService>();
        services.AddScoped<DataBroadcastService>();
        services.AddScoped<DataBroadcastRelayService>();
        services.AddScoped<PlaybackTicketService>();
        services.AddScoped<PlaybackPositionService>();
        services.AddScoped<LiveService>();
        services.AddSingleton<LiveWires>();
        services.AddScoped<StorageService>();
        services.AddScoped<EncodeProfileService>();
        services.AddScoped<EncodeDestinationService>();
        services.AddScoped<EncodeJobService>();
        services.AddScoped<EncodeAutoRunService>();
        services.AddScoped<SegmentVersionService>();
        services.AddScoped<SegmentSettingsService>();
        services.AddScoped<DataBroadcastSettingsService>();
        services.AddScoped<SegmentStatusService>();
        services.AddScoped<SkipEventService>();
        services.AddScoped<SeekEventService>();
        services.AddScoped<QualityService>();
        services.AddScoped<QualityThresholdService>();
        services.AddScoped<QualityIncidentService>();
        services.AddScoped<QualityCandidateScoreService>();
        services.AddScoped<MigrationRecordService>();
        services.AddScoped<NotificationDestinationService>();
        services.AddScoped<NotificationPushService>();
        services.AddScoped<NotificationRuleService>();
        services.AddScoped<NotificationWatchService>();
        services.AddScoped<NotificationDeliveryService>();
        services.AddScoped<NotificationSettingsService>();
        services.AddScoped<LogSettingsService>();
        services.AddScoped<LogLineService>();
        services.TryAddSingleton(LogExportLimits.Default);
        services.TryAddSingleton(provider => new LogRedactionTargets(
            [
                .. provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.HostNames(),
                .. provider.GetRequiredService<PublicOrigin>().Address is { } origin ? [origin.Host] : Array.Empty<string>(),
            ],
            provider.GetRequiredService<LogStoragePlaces>().Paths));
        services.AddSingleton<NoticeTrials>();
        services.AddSingleton<PlaybackTicketGate>();

        return services;
    }

    public static IServiceCollection AddTrustedProxies(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<ProxyTrustOptions>, ProxyTrustValidation>();
        services.AddOptions<ProxyTrustOptions>()
            .Configure(options =>
            {
                options.KnownProxies = configuration[TrustedProxies.ProxiesKey];
                options.KnownNetworks = configuration[TrustedProxies.NetworksKey];
            })
            .ValidateOnStart();

        services.AddSingleton(provider =>
            provider.GetRequiredService<IOptions<ProxyTrustOptions>>().Value.Read());

        services.AddOptions<ForwardedHeadersOptions>().Configure<TrustedProxies>(Trusting);
        services.AddHostedService<TrustedProxyDiagnosis>();

        return services;
    }

    public static IServiceCollection AddPublicOrigin(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<PublicOriginOptions>, PublicOriginValidation>();
        services.AddOptions<PublicOriginOptions>()
            .Configure(options => options.Origin = configuration[PublicOrigin.Key])
            .ValidateOnStart();

        services.AddSingleton(provider =>
            provider.GetRequiredService<IOptions<PublicOriginOptions>>().Value.Read());
        services.AddSingleton(provider =>
            provider.GetRequiredService<PublicOrigin>().Address is { } address ? OwnHost.Of([address]) : OwnHost.Unnamed);
        services.AddSingleton(provider =>
            provider.GetRequiredService<PublicOrigin>().Address is { } address ? NoticeLinkBase.At(address) : NoticeLinkBase.None);

        services.AddHostedService<PublicOriginDiagnosis>();

        return services;
    }

    private static void Trusting(ForwardedHeadersOptions options, TrustedProxies trusted)
    {
        options.ForwardedHeaders = trusted.TrustsNothing
            ? ForwardedHeaders.None
            : ForwardedHeaders.XForwardedFor
              | ForwardedHeaders.XForwardedProto
              | ForwardedHeaders.XForwardedHost;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        foreach (IPAddress proxy in trusted.Proxies)
        {
            options.KnownProxies.Add(proxy);
        }

        foreach (IPNetwork network in trusted.Networks)
        {
            options.KnownIPNetworks.Add(network);
        }
    }
}

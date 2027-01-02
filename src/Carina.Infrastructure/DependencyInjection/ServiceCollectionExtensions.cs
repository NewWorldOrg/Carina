using Carina.Domain.Auth;
using Carina.Domain.Base;
using Carina.Domain.Captions;
using Carina.Domain.Channels;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Encodings;
using Carina.Domain.Events;
using Carina.Domain.Integrity;
using Carina.Domain.Logs;
using Carina.Domain.Machines;
using Carina.Domain.Migration;
using Carina.Domain.Notifications;
using Carina.Domain.Playback;
using Carina.Domain.Programmes;
using Carina.Domain.Quality;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;
using Carina.Domain.Scans;
using Carina.Domain.Segments;
using Carina.Domain.Streaming;
using Carina.Domain.Thumbnails;
using Carina.Domain.Viewing;
using Carina.Infrastructure.Auth;
using Carina.Infrastructure.Captions;
using Carina.Infrastructure.Channels;
using Carina.Infrastructure.Collection;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Driver;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Events;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Logos;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Machines;
using Carina.Infrastructure.Migration;
using Carina.Infrastructure.Notifications;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;
using Carina.Infrastructure.Playback;
using Carina.Infrastructure.Quality;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Reservations;
using Carina.Infrastructure.Rules;
using Carina.Infrastructure.Scanning;
using Carina.Infrastructure.Segments;
using Carina.Infrastructure.Streaming;
using Carina.Infrastructure.Thumbnails;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Carina.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCarinaInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DatabaseOptions>()
            .Configure(options => options.ConnectionString =
                configuration.GetConnectionString(DatabaseOptions.ConnectionStringName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<DriverOptions>()
            .Configure(options => options.SocketPath =
                configuration[DriverOptions.SocketPathKey] ?? DriverOptions.DefaultSocketPath)
            .ValidateDataAnnotations()
            .Validate(
                options => string.IsNullOrEmpty(options.SocketPath)
                    || options.SocketPath.StartsWith('/'),
                $"{DriverOptions.SocketPathKey} must be an absolute path.")
            .ValidateOnStart();

        services.AddOptions<SealingKeyOptions>()
            .Configure(options => options.Directory = configuration[SealingKeyOptions.DirectoryKey])
            .ValidateDataAnnotations()
            .Validate(
                options => string.IsNullOrEmpty(options.Directory)
                    || options.Directory.StartsWith('/'),
                $"{SealingKeyOptions.DirectoryKey} must be an absolute path.")
            .ValidateOnStart();

        services.AddDataProtection().SetApplicationName(SealingKeyOptions.ApplicationName);
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>, SealingKeyPlacement>();

        services.AddSingleton<IValidateOptions<IntegrityOptions>, IntegrityValidation>();
        services.AddOptions<IntegrityOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<RecordingOptions>, RecordingValidation>();
        services.AddOptions<RecordingOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<RecordingRetryOptions>, RecordingRetryValidation>();
        services.AddOptions<RecordingRetryOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<RecordingProgressOptions>, RecordingProgressValidation>();
        services.AddOptions<RecordingProgressOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<ThumbnailOptions>, ThumbnailValidation>();
        services.AddOptions<ThumbnailOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<CaptionOptions>, CaptionValidation>();
        services.AddOptions<CaptionOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<LearningOptions>, LearningValidation>();
        services.AddOptions<LearningOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<HearingOptions>, HearingValidation>();
        services.AddOptions<HearingOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<CollectionOptions>, CollectionValidation>();
        services.AddOptions<CollectionOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<LogoSweepOptions>, LogoSweepValidation>();
        services.AddOptions<LogoSweepOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<TranscodingOptions>, TranscodingValidation>();
        services.AddOptions<TranscodingOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<QualitySignalOptions>, QualitySignalValidation>();
        services.AddOptions<QualitySignalOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<EncodingOptions>, EncodingValidation>();
        services.AddSingleton<IValidateOptions<EncodingOptions>, RootsHeldApartValidation>();
        services.AddSingleton<IValidateOptions<EncodingOptions>, OneCardValidation>();
        services.AddOptions<EncodingOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<ProgrammeFeedOptions>, ProgrammeFeedValidation>();
        services.AddOptions<ProgrammeFeedOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<MachineOptions>, MachineValidation>();
        services.AddOptions<MachineOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<AuthOptions>, AuthValidation>();
        services.AddOptions<AuthOptions>()
            .Configure(options => options.ReadFrom(configuration))
            .ValidateOnStart();

        services.AddDbContext<CarinaDbContext>((provider, options) =>
            options.UseCarinaDatabase(provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));

        services.AddScoped<IAtomicWrite, DatabaseAtomicWrite>();
        services.AddScoped<IBoundedRead, DatabaseBoundedRead>();
        services.AddScoped<IAuthSessionRepository, AuthSessionRepository>();
        services.AddScoped<ILocalAccountRepository, LocalAccountRepository>();
        services.AddScoped<LocalAccountProvisioningDomainService>();
        services.AddScoped<LocalLoginDomainService>();
        services.AddScoped<PasswordChangeDomainService>();
        services.AddScoped<IOidcSettingsRepository, OidcSettingsRepository>();
        services.AddScoped<IOidcDirectory, OidcDirectory>();
        services.AddScoped<IBroadcastServiceRepository, BroadcastServiceRepository>();
        services.AddScoped<IStationLogoRepository, StationLogoRepository>();
        services.AddScoped<ILogoVisitRepository, LogoVisitRepository>();
        services.AddScoped<IProgrammeRepository, ProgrammeRepository>();
        services.AddScoped<IAnnouncedProgrammes>(provider => provider.GetRequiredService<IProgrammeRepository>());
        services.AddScoped<IProgrammeSearchRepository, ProgrammeSearchRepository>();
        services.AddScoped<ProgrammeSearchScopeDomainService>();
        services.AddScoped<IStreamVisitRepository, StreamVisitRepository>();
        services.AddScoped<ICollectionEpochRepository, CollectionEpochRepository>();
        services.AddScoped<IArchivedProgrammeRepository, ArchivedProgrammeRepository>();
        services.AddScoped<IGuideNames, GuideNames>();
        services.AddScoped<ICandidateChannelRepository, CandidateChannelRepository>();
        services.AddScoped<ISatelliteTransportStreamRepository, SatelliteTransportStreamRepository>();
        services.AddScoped<IScanRunRepository, ScanRunRepository>();
        services.AddScoped<IReservationRepository, ReservationRepository>();
        services.AddScoped<IReservationOutcomeRepository, ReservationOutcomeRepository>();
        services.AddScoped<IReservationRecordingContract, ReservationRecordingContract>();
        services.AddScoped<IRecordingLedger, RecordingLedger>();
        services.AddScoped<IEncodeWorkLedger, EncodeWorkLedger>();
        services.AddScoped<IntegrityClaimDomainService>();
        services.AddScoped<IIntegrityCheckRepository, IntegrityCheckRepository>();
        services.AddScoped<IPlaybackPositionRepository, PlaybackPositionRepository>();
        services.AddScoped<PlaybackArtefactDomainService>();
        services.AddScoped<SourcePlacementDomainService>();
        services.AddScoped<ILearningExtractionRepository, LearningExtractionRepository>();
        services.AddScoped<ILearningDataRepository, LearningDataRepository>();
        services.AddScoped<ILearningBacklog, LearningBacklogReader>();
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<ICatalogWorklist, CatalogWorklist>();
        services.AddScoped<ISegmentModelVersionRepository, SegmentModelVersionRepository>();
        services.AddScoped<IRecordingDetectionRepository, RecordingDetectionRepository>();
        services.AddScoped<ISkipEventRepository, SkipEventRepository>();
        services.AddScoped<ISeekEventRepository, SeekEventRepository>();
        services.AddScoped<IDetectionWorklist, DetectionWorklist>();
        services.AddScoped<IHeardWordsRepository, HeardWordsRepository>();
        services.AddScoped<IHearingWorklist, HearingWorklist>();
        services.AddScoped<IHearingCounter, HearingCounter>();
        services.AddScoped<ISponsorSightingRepository, SponsorSightingRepository>();
        services.AddScoped<ISightingWorklist, SightingWorklist>();
        services.AddScoped<ISegmentSettingsRepository, SegmentSettingsRepository>();
        services.AddScoped<IDataBroadcastSettingsRepository, DataBroadcastSettingsRepository>();
        services.AddScoped<ISegmentLearningRoundRepository, SegmentLearningRoundRepository>();
        services.AddScoped<ILearningMaterialChanges, LearningMaterialChanges>();
        services.AddScoped<ITrainingWorklist, TrainingWorklist>();
        services.AddScoped<IMigrationRecordRepository, MigrationRecordRepository>();
        services.AddScoped<IEncodeProfileRepository, EncodeProfileRepository>();
        services.AddScoped<IEncodeDestinationRepository, EncodeDestinationRepository>();
        services.AddScoped<IEncodeJobRepository, EncodeJobRepository>();
        services.AddScoped<IEncodeIntakeReader, EncodeIntakeReader>();
        services.AddScoped<IEncodeAutoRunRepository, EncodeAutoRunRepository>();
        services.AddScoped<IEncodeQualityMeasurementRepository, EncodeQualityMeasurementRepository>();
        services.AddScoped<IEncodeStandingReader, EncodeStandingReader>();
        services.AddScoped<IEncodePaceReader, EncodePaceReader>();
        services.AddScoped<IEncodeScratchLedger, EncodeScratchLedger>();
        services.AddScoped<IEncodeChapterRepository, EncodeChapterRepository>();
        services.AddScoped<IQualityLedgerReader, QualityLedgerReader>();
        services.AddScoped<IQualityThresholdRepository, QualityThresholdRepository>();
        services.AddScoped<IQualityThresholdChangeRepository, QualityThresholdChangeRepository>();
        services.AddScoped<IQualitySignalSampleRepository, QualitySignalSampleRepository>();
        services.AddScoped<IQualitySessionMeasurementRepository, QualitySessionMeasurementRepository>();
        services.AddScoped<IQualitySignalRollupRepository, QualitySignalRollupRepository>();
        services.AddScoped<IQualitySignalReader, QualitySignalReader>();
        services.AddScoped<IQualityIncidentRepository, QualityIncidentRepository>();
        services.AddScoped<IQualitySupplyReader, QualitySupplyReader>();
        services.AddScoped<INoticeRepository, NoticeRepository>();
        services.AddScoped<INoticeSourceReader, NoticeSourceReader>();
        services.AddScoped<INotificationDestinationRepository, NotificationDestinationRepository>();
        services.AddScoped<INotificationRuleRepository, NotificationRuleRepository>();
        services.AddScoped<INotificationDeliveryRepository, NotificationDeliveryRepository>();
        services.AddScoped<INotificationSettingsRepository, NotificationSettingsRepository>();
        services.AddScoped<ILogLineRepository, LogLineRepository>();
        services.AddScoped<ILogSettingsRepository, LogSettingsRepository>();
        services.AddScoped<LogRetentionDomainService>();
        services.AddScoped<DriverLogDomainService>();
        services.AddScoped<ILogSubjectLabelReader, LogSubjectLabelReader>();
        services.AddScoped<ILogRecordingReader, LogRecordingReader>();
        services.AddScoped<LogLineDomainService>();
        services.AddScoped<IProgrammeWatchRepository, ProgrammeWatchRepository>();
        services.AddScoped<ProgrammeWatchDomainService>();
        services.AddScoped<NotificationRuleDomainService>();
        services.AddScoped<NotificationDestinationDomainService>();
        services.AddScoped<NotificationDeliveryDomainService>();
        services.AddScoped<NotificationIntakeDomainService>();
        services.AddScoped<PushHandlingDomainService>();
        services.AddScoped<QualitySessionMeasuringDomainService>();
        services.AddScoped<SupplyWatchDomainService>();
        services.AddScoped<SignalSampleRound>();
        services.AddScoped<SupplyWatchRound>();
        services.TryAddSingleton<ISupplyStandingBoard, SupplyStandingBoard>();
        services.AddScoped<QualitySignalRollupRound>();
        services.AddScoped<QualityThresholdMeasureRound>();
        services.AddScoped<CandidateScoreRound>();
        services.AddScoped<EncodeQueueDomainService>();
        services.AddScoped<EncodeSetDomainService>();
        services.AddScoped<EncodeQualityDomainService>();
        services.AddScoped<EncodeFallingBehindDomainService>();
        services.AddScoped<EncodeSetGroundReader>();
        services.AddScoped<RecordingEncodeDomainService>();
        services.AddScoped<ArtefactRewriteDomainService>();
        services.AddScoped<EncodeCaptionTrackDomainService>();
        services.AddScoped<EncodeScratchFiles>();
        services.AddScoped<EncodeScratchCleaner>();
        services.AddScoped<IRecordingEncodes, RecordingEncodes>();
        services.AddScoped<EncodeArtefactPlacer>();
        services.AddScoped<EncodeArtefactSuccession>();
        services.AddScoped<IEncodeAutoRunReader, EncodeAutoRunReader>();
        services.AddScoped<ILearningWorklist, LearningWorklist>();
        services.AddScoped<IOccupancyReader, OccupancyReader>();
        services.AddScoped<CatalogMatching>();
        services.AddScoped<SegmentDetecting>();
        services.AddScoped<ISegmentTrainer, SegmentTrainer>();
        services.AddScoped<ViewerActionIntakeDomainService>();
        services.AddScoped<LearningExtractionRecoveryDomainService>();
        services.AddScoped<SegmentLearningRoundDomainService>();
        services.AddScoped<CatalogMatchingDomainService>();
        services.AddScoped<NextProgrammeDomainService>();
        services.AddScoped<SegmentContextDomainService>();
        services.AddScoped<SpeechModelDomainService>();
        services.AddScoped<CaptionTrackMux>();
        services.AddScoped<ICaptionTrackWorklist, CaptionTrackWorklist>();
        services.AddScoped<IArtefactCaptioning, ArtefactCaptionTracks>();
        services.AddScoped<EncodeChapterChoices>();
        services.AddScoped<ChapterRewriteMux>();
        services.AddScoped<IChapterRewriteWorklist, ChapterRewriteWorklist>();
        services.AddScoped<ArtefactChapterRewrites>();
        services.AddScoped<EncodeJobRunner>();
        services.AddScoped<EncodeRestart>();
        services.AddScoped<EncodeIntakeRound>();
        services.AddScoped<EncodeQualitySamples>();
        services.AddScoped<IEncodeQualitySamples>(provider => provider.GetRequiredService<EncodeQualitySamples>());
        services.AddScoped<EncodeQualityMeasurer>();
        services.AddScoped<EncodeQualityRound>();
        services.AddScoped<NotificationIntakeRound>();
        services.AddScoped<ProgrammeWatchRound>();
        services.AddScoped<NotificationDeliveryRound>();
        services.AddScoped<IThumbnailWorklist, ThumbnailWorklist>();
        services.AddScoped<ICaptionWorklist, CaptionWorklist>();
        services.AddScoped<CaptionRequeueDomainService>();
        services.AddScoped<IDataBroadcastWorklist, DataBroadcastWorklist>();
        services.AddScoped<DataBroadcastRequeueDomainService>();
        services.AddScoped<IChannelScanOrchestrator, ChannelScanOrchestrator>();
        services.AddScoped<ScanApplier>();
        services.AddScoped<IBroadcastStreamDirectory, BroadcastStreamDomainService>();
        services.AddScoped<ITunerCapacityDirectory, TunerCapacityDirectory>();
        services.AddScoped<IServiceTuningDirectory, ServiceTuningDomainService>();
        services.AddScoped<LiveChannelDomainService>();
        services.AddScoped<CandidateChannelDomainService>();
        services.AddScoped<ScanPlanningDomainService>();
        services.AddScoped<ChannelRotationDomainService>();
        services.AddScoped<ChannelLineupDomainService>();
        services.AddScoped<StationLogoDomainService>();
        services.AddScoped<IServiceReachSettingsRepository, ServiceReachSettingsRepository>();
        services.AddScoped<ITuneFailureReporter, CandidateTuneFailureReporter>();
        services.AddScoped<ReservationOutcomeDomainService>();
        services.AddScoped<ReservationPlanningDomainService>();
        services.AddScoped<ReservationSchedulingService>();
        services.AddScoped<ReservationOutcomeService>();
        services.AddScoped<ReservationGuideService>();
        services.AddScoped<BroadcastGroupDomainService>();
        services.AddScoped<BroadcastGroupService>();
        services.AddScoped<RuleMatcher>();
        services.AddScoped<IRuleRepository, RuleRepository>();
        services.AddScoped<RuleWithdrawalDomainService>();
        services.AddScoped<RuleTakingDomainService>();
        services.AddScoped<RuleApplicationService>();
        services.AddScoped<ProgrammeWriter>();
        services.AddScoped<StreamVisitor>();
        services.AddScoped<CollectionRound>();
        services.AddScoped<WalkOpeningLook>();
        services.AddScoped<LogoVisitor>();
        services.AddScoped<LogoWriter>();
        services.AddScoped<LogoRound>();
        services.AddScoped<ProgrammeArchivingDomainService>();
        services.AddScoped<ArchiveTransfer>();

        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient<IOidcGateway, OidcGateway>();
        services.TryAddSingleton(new RuleApplicationSettings());
        services.TryAddSingleton(new RecalculationSettings());
        services.TryAddSingleton(new ReservationOutcomeSettings());
        services.AddSingleton<ReservationRecalculationHostedService>();
        services.TryAddSingleton<IRecalculationNotice>(provider =>
            provider.GetRequiredService<ReservationRecalculationHostedService>());
        services.TryAddSingleton<IRecalculationPass>(provider =>
            provider.GetRequiredService<ReservationRecalculationHostedService>());
        services.TryAddSingleton(new RuleApplySettings());
        services.TryAddSingleton<RuleApplyNow>();
        services.TryAddSingleton<SessionPolicy>(provider =>
            provider.GetRequiredService<IOptions<AuthOptions>>().Value.ReadSession());
        services.TryAddSingleton(PasswordHashPolicy.Default);
        services.TryAddSingleton<LoginRatePolicy>(provider =>
            provider.GetRequiredService<IOptions<AuthOptions>>().Value.ReadLogin());
        services.TryAddSingleton(OidcLoginPolicy.Default);
        services.TryAddSingleton<OidcDirectoryCache>();
        services.TryAddSingleton<IOidcReachability, OidcReachability>();
        services.TryAddSingleton<IPendingOidcLoginStore, PendingOidcLoginStore>();
        services.TryAddSingleton(PlaybackTicketPolicy.Default);
        services.TryAddSingleton<IPlaybackTicketStore, PlaybackTicketStore>();
        services.TryAddSingleton(PlaybackGrantPolicy.Default);
        services.TryAddSingleton<IPlaybackGrantStore, PlaybackGrantStore>();
        services.TryAddSingleton<IPasswordHasher, Argon2idPasswordHasher>();
        services.TryAddSingleton<ClientSecretSeal>();
        services.TryAddSingleton<ILoginThrottle, LoginThrottle>();
        services.AddSingleton<IDriverStatusReader, MonitoredDriverStatusReader>();
        services.AddSingleton<DriverIpcClient>();
        services.AddSingleton<IDriverClient>(provider => provider.GetRequiredService<DriverIpcClient>());
        services.AddSingleton<IRecordingMoveDriver>(provider => provider.GetRequiredService<DriverIpcClient>());
        services.AddSingleton<IRecordingDiskDriver>(provider => provider.GetRequiredService<DriverIpcClient>());
        services.AddSingleton<IConditionalAccessCardReader>(provider => provider.GetRequiredService<DriverIpcClient>());
        services.AddSingleton<ICardReaderStatusReader>(provider => provider.GetRequiredService<DriverIpcClient>());
        services.AddSingleton<DriverConnectionMonitor>();
        services.AddSingleton<ScanRunner>();
        services.AddSingleton<DriverSignalRelay>();
        services.AddSingleton<IDriverSignals>(provider =>
            provider.GetRequiredService<DriverSignalRelay>());
        services.TryAddSingleton<IDriverSessionResyncHook, OrphanRecoveryService>();
        services.TryAddSingleton(DriverSupervisionSettings.Default);
        services.TryAddSingleton(StorageMonitorSettings.Default);
        services.TryAddSingleton<StorageMonitor>();
        services.TryAddSingleton<DiskFolderLooks>();
        services.TryAddSingleton<DiskPrecheckService>();
        services.TryAddSingleton<RecordingSettings>(provider =>
            provider.GetRequiredService<IOptions<RecordingOptions>>().Value.Read());
        services.TryAddSingleton(ScanSettings.Default);
        services.TryAddSingleton(RollingHorizon.Default);
        services.TryAddSingleton<IntegritySettings>(provider =>
            provider.GetRequiredService<IOptions<IntegrityOptions>>().Value.Read());
        services.TryAddSingleton<IRecordingFileSurvey, LocalRecordingFileSurvey>();
        services.TryAddSingleton<LocalWrittenFileSurvey>();
        services.TryAddSingleton<IWrittenFileSurvey>(provider => provider.GetRequiredService<LocalWrittenFileSurvey>());
        services.TryAddSingleton<DriverStrayFileEraser>();
        services.TryAddSingleton<LocalStrayFileEraser>();
        services.TryAddSingleton<IStrayFileEraser, PlacedStrayFileEraser>();
        services.TryAddSingleton<IPlaybackFileStore, LocalPlaybackFileStore>();
        services.TryAddSingleton<IArtefactOpenings, ArtefactOpenings>();
        services.TryAddSingleton<IFreeSpaceReader, DriveFreeSpace>();
        services.TryAddSingleton<IArtefactCodecReader>(provider => new FfprobeArtefactCodecs(
            provider.GetRequiredService<IPlaybackFileStore>(),
            provider.GetRequiredService<MachineSettings>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IntegrityCheckJob>();
        services.AddSingleton<IIntegrityCheckWatch>(provider => provider.GetRequiredService<IntegrityCheckJob>());
        services.TryAddSingleton<ThumbnailSettings>(provider =>
            provider.GetRequiredService<IOptions<ThumbnailOptions>>().Value.Read());
        services.TryAddSingleton<IThumbnailRenderer, FfmpegThumbnailRenderer>();
        services.TryAddSingleton<CaptionSettings>(provider =>
            provider.GetRequiredService<IOptions<CaptionOptions>>().Value.Read());
        services.TryAddSingleton<CaptionShelf>();
        services.TryAddSingleton<ICaptionRecords>(provider => provider.GetRequiredService<CaptionShelf>());
        services.TryAddSingleton<ICaptionTranscriber, FfmpegCaptionTranscriber>();
        services.TryAddSingleton<DataBroadcastShelf>();
        services.TryAddSingleton<IDataBroadcastRecords>(provider => provider.GetRequiredService<DataBroadcastShelf>());
        services.TryAddSingleton<IRecordingClockStart, FfprobeRecordingClockStart>();
        services.TryAddSingleton<IDataBroadcastTaker, TransportStreamDataBroadcastTaker>();
        services.TryAddSingleton(BroadcasterRelaySettings.Default);
        services.TryAddSingleton<IRelayNetwork, SystemRelayNetwork>();
        services.TryAddSingleton(OwnHost.Unnamed);
        services.TryAddSingleton<IBroadcasterRelay, BroadcasterRelay>();
        services.TryAddSingleton(HybridcastRelaySettings.Default);
        services.TryAddSingleton<IHybridcastRelay, HybridcastRelay>();
        services.TryAddSingleton<IHybridcastLaunches, HybridcastLaunchShelf>();
        services.TryAddSingleton<RecordingReadTurn>();
        services.TryAddSingleton<IWatching, TranscodersInUse>();
        services.AddScoped<IScrubFrames, Scrubber>();
        services.AddScoped<IDrawnThumbnails, DrawnThumbnails>();
        services.TryAddSingleton(new StreamAttributeSettings());
        services.TryAddSingleton<LiveTranscodeSettings>(provider =>
            provider.GetRequiredService<IOptions<TranscodingOptions>>().Value.ReadLive());
        services.TryAddSingleton(new OnTheFlySettings());
        services.TryAddSingleton<TranscodeBudgetSettings>(provider =>
            provider.GetRequiredService<IOptions<TranscodingOptions>>().Value.Read());
        services.TryAddSingleton<ITranscodeBudget, TranscodeBudget>();
        services.TryAddSingleton(new LiveWireSettings());
        services.TryAddSingleton(new LiveFanoutSettings());
        services.TryAddSingleton(new LiveSessionSettings());
        services.TryAddSingleton(new LiveStraySettings());
        services.TryAddSingleton<LiveLeases>();
        services.TryAddSingleton<ILiveLeases>(provider => provider.GetRequiredService<LiveLeases>());
        services.TryAddSingleton<ILiveSupply, DriverLiveSupply>();
        services.TryAddSingleton<ILiveTranscoderFactory, LiveTranscoderFactory>();
        services.TryAddSingleton<LiveSessionManager>();
        services.TryAddSingleton<ILiveSessionManager>(provider => provider.GetRequiredService<LiveSessionManager>());
        services.TryAddSingleton<ILiveSessionLedger>(provider => provider.GetRequiredService<LiveSessionManager>());
        services.TryAddSingleton<ILiveDepartureLedger, LiveDepartureLedger>();
        services.TryAddSingleton(new HlsSettings());
        services.TryAddSingleton<HlsKeys>();
        services.TryAddSingleton<IHlsKeys>(provider => provider.GetRequiredService<HlsKeys>());
        services.TryAddSingleton<IHlsKeyRevocation>(provider => provider.GetRequiredService<IHlsKeys>());
        services.TryAddScoped<ISoundOnAir, SoundOnAir>();
        services.TryAddSingleton<IStreamAttributeReader, FfprobeStreamAttributeReader>();
        services.TryAddSingleton<MachineSettings>(provider =>
            provider.GetRequiredService<IOptions<MachineOptions>>().Value.Read() with
            {
                Card = CardKinds.Agreed(
                    EncodeEncoders.CardOf(provider.GetRequiredService<EncodeSettings>().Prefer),
                    LiveEncoders.CardOf(provider.GetRequiredService<LiveTranscodeSettings>().Prefer)),
            });
        services.TryAddSingleton<QualitySignalSettings>(provider =>
            provider.GetRequiredService<IOptions<QualitySignalOptions>>().Value.Read());
        services.TryAddSingleton<EncodeSettings>(provider =>
            provider.GetRequiredService<IOptions<EncodingOptions>>().Value.Read());
        services.TryAddSingleton<EncodePlaces>();
        services.TryAddSingleton<RecordingSources>();
        services.TryAddTransient(provider => LogStoragePlaces.Of(
        [
            .. provider.WhereRecordingsAreMounted(),
            provider.GetRequiredService<RecordingSettings>().DisksFolder,
            .. provider.GetRequiredService<EncodeSettings>().OutputRoots.Select(root => root.Path),
            provider.GetRequiredService<EncodeSettings>().WorkedIn,
            provider.GetRequiredService<ThumbnailSettings>().WrittenTo,
            provider.GetRequiredService<CaptionSettings>().WrittenTo,
        ]));
        services.TryAddSingleton<IEncodeArtefactWeigher, LocalEncodeArtefactWeigher>();
        services.TryAddSingleton(new NotificationIntakeSettings());
        services.TryAddSingleton(NoticeLinkBase.None);
        services.TryAddSingleton(new NotificationDeliverySettings());
        services.TryAddSingleton<INoticeNetwork, SystemNoticeNetwork>();
        services.TryAddSingleton<NoticeLine>(provider => new NoticeLine(
            provider.GetRequiredService<INoticeNetwork>(),
            provider.GetRequiredService<BroadcasterRelaySettings>().UserAgent,
            provider.GetRequiredService<TimeProvider>(),
            NoticeLine.UsualDeadline));
        services.TryAddSingleton<WebhookUrlSeal>();
        services.TryAddSingleton<PushSubscriptionSeal>();
        services.TryAddSingleton<PushServerKey>();
        services.TryAddSingleton<PushMessages>();
        services.TryAddSingleton<NoticeDispatch>();
        services.TryAddSingleton<UnwrittenDeliveries>();
        services.TryAddSingleton<LooksThatFailed>();
        services.TryAddSingleton<TroublesAlreadyTold>();
        services.TryAddSingleton<EncodeQueueTurn>();
        services.TryAddSingleton<EncodeQualityInHand>();
        services.TryAddSingleton<EncodeQualityRoom>();
        services.TryAddSingleton<IQualityProgramme, FfmpegQualityProgramme>();
        services.TryAddSingleton<OutputRootDeclarations>();
        services.TryAddSingleton<TroublesToldLately>();
        services.TryAddSingleton<IRenameProbe, DirectoryRenameProbe>();
        services.TryAddSingleton<ISourceLengthReader>(provider => new FfprobeSourceLength(
            provider.GetRequiredService<MachineSettings>(),
            provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<ISourceHeadReader>(provider => new FfprobeSourceHead(
            provider.GetRequiredService<MachineSettings>(),
            provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IStrayProgrammes, StrayProgrammes>();
        services.TryAddSingleton<IMachineCapabilityReader, MachineCapabilityReader>();
        services.TryAddSingleton<ILiveEncoderSelector, LiveEncoderSelection>();
        services.TryAddSingleton<IOnTheFlyPlayer, OnTheFlyPlayer>();
        services.AddSingleton<ThumbnailJob>();
        services.AddSingleton<CaptionJob>();
        services.AddSingleton<DataBroadcastJob>();
        services.TryAddSingleton(LearningFollowSettings.Default);
        services.TryAddSingleton<FollowedToTheEnd>();
        services.TryAddSingleton<LowestPriorityScheduler>();
        services.TryAddSingleton<LearningRecords>();
        services.TryAddSingleton<ILearningFollower, FfmpegLearningFollower>();
        services.AddSingleton<LearningFollowJob>();
        services.TryAddSingleton(LearningBacklogSettings.Default);
        services.TryAddSingleton<LearningImportSettings>(provider =>
            provider.GetRequiredService<IOptions<LearningOptions>>().Value.Read());
        services.TryAddSingleton<IReducedCopyImporter, FfmpegReducedCopyImporter>();
        services.TryAddSingleton<ReducedCopyImports>();
        services.AddSingleton<LearningBacklogJob>();
        services.TryAddSingleton(CatalogMatchingSettings.Default);
        services.AddSingleton<CatalogMatchingJob>();
        services.TryAddSingleton(SegmentDetectionSettings.Default);
        services.TryAddSingleton<MatchedAtOnce>();
        services.AddSingleton<SegmentDetectionJob>();
        services.TryAddSingleton<WordsHearingSettings>(provider =>
            provider.GetRequiredService<IOptions<HearingOptions>>().Value.Read());
        services.TryAddSingleton<SpeechModels>(provider =>
            KnownSpeechModels.On(provider.GetRequiredService<WordsHearingSettings>()));
        services.TryAddSingleton(SpeechModelDownloadSettings.Default);
        services.TryAddSingleton<SpeechModelFolder>();
        services.TryAddSingleton<SpeechModelFetcher>();
        services.TryAddSingleton<SpeechModelBoard>();
        services.TryAddSingleton<ISpeechModelStandings>(provider =>
            provider.GetRequiredService<SpeechModelBoard>());
        services.TryAddSingleton<ChosenAtOnce>();
        services.AddSingleton<SpeechModelJob>();
        services.TryAddSingleton<IWordsListener, WhisperWordsListener>();
        services.AddSingleton<WordsHearingJob>();
        services.TryAddSingleton(SponsorLettersSettings.Default);
        services.TryAddSingleton<ISponsorLettersReader, FfmpegSponsorLettersReader>();
        services.AddSingleton<SponsorLettersJob>();
        services.TryAddSingleton(SegmentTrainingSettings.Default);
        services.AddSingleton<SegmentTrainingJob>();
        services.TryAddSingleton(ChapterRewriteSettings.Default);
        services.AddSingleton<ChapterRewriteJob>();
        services.TryAddSingleton<IThumbnailRemaker>(provider =>
            provider.GetRequiredService<ThumbnailJob>());
        services.TryAddSingleton<CollectionSettings>(provider =>
            provider.GetRequiredService<IOptions<CollectionOptions>>().Value.Read());
        services.TryAddSingleton<LogoSweepSettings>(provider =>
            provider.GetRequiredService<IOptions<LogoSweepOptions>>().Value.Read());
        services.TryAddSingleton<ProgrammeFeedSettings>(provider =>
            provider.GetRequiredService<IOptions<ProgrammeFeedOptions>>().Value.Read());
        services.TryAddSingleton<RescanNoticeBoard>();
        services.TryAddSingleton<CollectionBoost>();
        services.TryAddSingleton(new AppEventHub());
        services.TryAddSingleton<IAppEventPublisher>(provider =>
            provider.GetRequiredService<AppEventHub>());
        services.TryAddSingleton<LogLineBuffer>();
        services.TryAddSingleton<DriverLogReadability>();
        services.TryAddSingleton<LogLineWriterJob>();
        services.AddHostedService(provider => provider.GetRequiredService<LogLineWriterJob>());
        services.AddHostedService<LocalAccountBootstrap>();
        services.AddHostedService<ClientSecretSealing>();
        services.AddHostedService<AuthUpkeepJob>();
        services.AddHostedService(provider => provider.GetRequiredService<KnownRecordingDisks>());
        services.AddHostedService<DriverConnectionSupervisor>();
        services.AddHostedService<AppEventHubLifetime>();
        services.AddHostedService(provider => provider.GetRequiredService<ScanRunner>());
        services.AddHostedService<EpgCollector>();
        services.AddHostedService<RideAlongHarvester>();
        services.AddHostedService<LogoCollector>();
        services.AddHostedService<LiveStraySweep>();
        services.AddHostedService<EncodeMountCheck>();
        services.AddHostedService<LowestPriorityCheck>();
        services.AddHostedService<EncodeDispatch>();
        services.AddHostedService<EncodeIntakeJob>();
        services.AddHostedService<EncodeQualityJob>();
        services.AddHostedService<NotificationIntakeJob>();
        services.AddHostedService<NotificationDeliveryJob>();
        services.AddHostedService<LogRetentionJob>();
        services.AddHostedService<DriverLogReadingJob>();
        services.AddHostedService<SignalSampleJob>();
        services.AddHostedService<QualitySignalRollupJob>();
        services.AddHostedService<SupplyWatchJob>();
        services.AddHostedService<QualityThresholdMeasureJob>();
        services.AddHostedService(provider => provider.GetRequiredService<IntegrityCheckJob>());
        services.AddHostedService(provider => provider.GetRequiredService<ThumbnailJob>());
        services.AddHostedService(provider => provider.GetRequiredService<CaptionJob>());
        services.AddHostedService(provider => provider.GetRequiredService<DataBroadcastJob>());
        services.AddHostedService(provider => provider.GetRequiredService<LearningFollowJob>());
        services.AddHostedService(provider => provider.GetRequiredService<LearningBacklogJob>());
        services.AddHostedService(provider => provider.GetRequiredService<CatalogMatchingJob>());
        services.AddHostedService(provider => provider.GetRequiredService<SegmentDetectionJob>());
        services.AddHostedService(provider => provider.GetRequiredService<SpeechModelJob>());
        services.AddHostedService(provider => provider.GetRequiredService<WordsHearingJob>());
        services.AddHostedService(provider => provider.GetRequiredService<SponsorLettersJob>());
        services.AddHostedService(provider => provider.GetRequiredService<SegmentTrainingJob>());
        services.AddHostedService(provider => provider.GetRequiredService<ChapterRewriteJob>());
        services.AddHostedService(provider =>
            provider.GetRequiredService<ReservationRecalculationHostedService>());

        services.AddCarinaRecording();

        return services;
    }
}

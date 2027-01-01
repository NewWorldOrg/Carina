using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Scans;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using static Carina.Infrastructure.Tests.Fixtures.Persistence.CarinaModel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Persistence;

internal sealed class ConventionProbe
{
    public int Id { get; set; }
    public DateTime RecordedAt { get; set; }
}

[Trait("Category", "Unit")]
public sealed class CarinaDbContextTests
{
    private static readonly DateTime At = new(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NamesTablesAndColumnsInSnakeCase()
    {
        using ProbeDbContext context = Probe();

        IEntityType entity = context.Model.FindEntityType(typeof(ConventionProbe))!;

        Assert.Equal("convention_probe", entity.GetTableName());
        Assert.Equal("recorded_at", entity.FindProperty(nameof(ConventionProbe.RecordedAt))!.GetColumnName());
    }

    [Fact]
    public void RoutesEveryDateTimeThroughTheUtcConverter()
    {
        using ProbeDbContext context = Probe();

        IProperty property = context.Model.FindEntityType(typeof(ConventionProbe))!
            .FindProperty(nameof(ConventionProbe.RecordedAt))!;

        Assert.IsType<UtcDateTimeConverter>(property.GetValueConverter());
    }

    [Fact]
    public void NoValueObjectOfThisDomainIsAnEntityInItsOwnRight()
    {
        using CarinaDbContext context = Context();

        Assert.DoesNotContain(
            Schema(context).GetEntityTypes(),
            entity => entity.FindOwnership() is not null);
    }

    [Fact]
    public void EveryTableOfThisDomainIsNamedInSnakeCase()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [
                "archived_programme",
                "auth_session",
                "broadcast_service",
                "candidate_channel",
                "collection_epoch",
                "data_broadcast_settings",
                "encode_auto_run",
                "encode_chapter",
                "encode_destination",
                "encode_job",
                "encode_profile",
                "encode_quality_measurement",
                "encode_scratch_file",
                "integrity_check",
                "integrity_finding",
                "local_account",
                "log_line",
                "log_settings",
                "logo_visit",
                "migration_channel_proposal",
                "migration_detail",
                "migration_loss",
                "migration_rule_proposal",
                "migration_run",
                "migration_standing",
                "migration_tally",
                "notification_delivery",
                "notification_destination",
                "notification_event",
                "notification_rule",
                "notification_settings",
                "notification_watch",
                "oidc_config",
                "playback_position",
                "programme",
                "quality_incident",
                "quality_session_measurement",
                "quality_signal_rollup",
                "quality_signal_sample",
                "quality_threshold",
                "quality_threshold_change",
                "recording",
                "recording_disk",
                "recording_move",
                "reservation",
                "reservation_outcome",
                "rule",
                "satellite_transport_stream",
                "scan_run",
                "scan_run_attempt",
                "segment_catalog_entry",
                "segment_catalog_occurrence",
                "segment_detection",
                "segment_extraction",
                "segment_heard_words",
                "segment_hearing",
                "segment_learning_data",
                "segment_learning_round",
                "segment_model_version",
                "segment_seek_event",
                "segment_settings",
                "segment_sighting",
                "segment_skip_event",
                "segment_sponsor_sighting",
                "service_reach_config",
                "station_logo",
                "stream_visit",
                "stream_visit_tally",
            ],
            Schema(context).GetEntityTypes()
                .Where(entity => entity.FindOwnership() is null)
                .Select(entity => entity.GetTableName())
                .OfType<string>()
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheOnlyShapeReadFromAQueryRatherThanATableIsTheSearchAcrossBothLayers()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [nameof(ProgrammeMatch)],
            Schema(context).GetEntityTypes()
                .Where(entity => entity.GetTableName() is null)
                .Select(entity => entity.ClrType.Name)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryTimeOfThisDomainGoesThroughTheUtcConverter()
    {
        using CarinaDbContext context = Context();

        IProperty[] times = Schema(context).GetEntityTypes()
            .SelectMany(EveryProperty)
            .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?))
            .ToArray();

        Assert.NotEmpty(times);
        Assert.All(times, property => Assert.IsType<UtcDateTimeConverter>(property.GetValueConverter()));
    }

    [Fact]
    public void TwoCandidatesMayBeTunedByTheVerySameParameters()
    {
        using CarinaDbContext context = Context();
        var carrying = TuningParameters.Terrestrial(27);

        context.Attach(Candidate(1, carrying));

        context.Add(Candidate(2, carrying));

        Assert.Equal(2, context.ChangeTracker.Entries<CandidateChannel>().Count());
    }

    [Fact]
    public void TwoCandidatesMayCarryTheVerySameReading()
    {
        using CarinaDbContext context = Context();
        var measured = SignalMeasurement.WithLock(At, 21_000);
        CandidateChannel first = Candidate(1, TuningParameters.Terrestrial(27));
        CandidateChannel second = Candidate(2, TuningParameters.Terrestrial(27));
        first.RecordTuningSuccess(measured, At);
        second.RecordTuningSuccess(measured, At);
        context.Attach(first);

        context.Add(second);

        Assert.Equal(2, context.ChangeTracker.Entries<CandidateChannel>().Count());
    }

    [Fact]
    public void TwoAttemptsMayBeTunedByTheVerySameParametersAndCarryTheVerySameReading()
    {
        using CarinaDbContext context = Context();
        var carrying = TuningParameters.Terrestrial(27);
        var measured = SignalMeasurement.WithLock(At, 21_000);
        context.Attach(Attempt(carrying, measured));

        context.Add(Attempt(carrying, measured));

        Assert.Equal(2, context.ChangeTracker.Entries<ScanRunAttempt>().Count());
    }

    [Fact]
    public void OneReadingMayBeKeptByBothAnAttemptAndACandidateAtOnce()
    {
        using CarinaDbContext context = Context();
        var measured = SignalMeasurement.WithLock(At, 21_000);
        CandidateChannel candidate = Candidate(1, TuningParameters.Terrestrial(27));
        candidate.RecordTuningSuccess(measured, At);
        context.Attach(Attempt(TuningParameters.Terrestrial(27), measured));

        context.Add(candidate);

        Assert.Single(context.ChangeTracker.Entries<CandidateChannel>());
    }

    [Fact]
    public void TheCarinaModelDeclaresNoBoundaryBreakingForeignKeys()
    {
        using CarinaDbContext context = Context();

        Assert.Empty(PersistenceBoundaryRules.BoundaryBreakingForeignKeys(context.Model));
    }

    [Fact]
    public void EveryEntityInTheCarinaModelDeclaresWhichFamilyItBelongsTo()
    {
        using CarinaDbContext context = Context();

        Assert.Empty(PersistenceBoundaryRules.UnclassifiedEntityTypes(context.Model));
    }

    [Fact]
    public void BothSidesOfTheReservationBoundaryAreInTheModelForTheRuleToWeigh()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["reservation", "reservation_outcome", "rule"],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Reservations));

        Assert.NotEmpty(PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.ChannelDefinitions));
        Assert.NotEmpty(PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.ProgrammeCache));
    }

    [Fact]
    public void TheLedgerIsInTheModelForThoseRulesToWeigh()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["recording", "recording_disk", "recording_move"],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Recordings));
    }

    [Fact]
    public void WhatTheLedgerCheckWritesIsItsOwnFamilyAndHoldsNoKeyIntoTheLedger()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["integrity_check", "integrity_finding"],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Integrity));

        IReadOnlyList<string> pointing = [.. context.Model
            .GetEntityTypes()
            .Single(entityType => entityType.GetTableName() == "integrity_finding")
            .GetForeignKeys()
            .Select(key => key.PrincipalEntityType.GetTableName() ?? string.Empty)];

        Assert.Equal(["integrity_check"], pointing);
    }

    [Fact(DisplayName = "the encode ledger is seven tables, and its foreign keys never leave it")]
    public void TheEncodeLedgerIsSevenTablesAndItsForeignKeysNeverLeaveIt()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [
                "encode_auto_run",
                "encode_chapter",
                "encode_destination",
                "encode_job",
                "encode_profile",
                "encode_quality_measurement",
                "encode_scratch_file",
            ],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Encodings));

        IReadOnlyList<string> pointing = [.. context.Model
            .GetEntityTypes()
            .Where(entityType => entityType.GetTableName() is { } table && table.StartsWith("encode_", StringComparison.Ordinal))
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Select(key => $"{key.DeclaringEntityType.GetTableName()} -> {key.PrincipalEntityType.GetTableName()}")
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            [
                "encode_chapter -> encode_job",
                "encode_destination -> encode_profile",
                "encode_job -> encode_destination",
                "encode_job -> encode_profile",
                "encode_scratch_file -> encode_job",
            ],
            pointing);
    }

    [Fact(DisplayName = "an encode job reaches the recording it encodes by value, not by key")]
    public void AnEncodeJobReachesTheRecordingItEncodesByValue()
    {
        using CarinaDbContext context = Context();

        IEntityType job = context.Model.GetEntityTypes().Single(entityType => entityType.GetTableName() == "encode_job");

        Assert.Contains("recording_id", job.GetProperties().Select(property => property.GetColumnName()), StringComparer.Ordinal);
        Assert.DoesNotContain(job.GetForeignKeys(), key => key.PrincipalEntityType.GetTableName() == "recording");
    }

    [Fact]
    public void ARecordingStillReachesTheServiceAndTheProgrammeItRecordedByValue()
    {
        using CarinaDbContext context = Context();

        IReadOnlyList<string> columns = [.. context.Model
            .GetEntityTypes()
            .Single(entityType => entityType.GetTableName() == "recording")
            .GetProperties()
            .Select(property => property.GetColumnName())];

        Assert.Contains("network_id", columns, StringComparer.Ordinal);
        Assert.Contains("service_id", columns, StringComparer.Ordinal);
        Assert.Contains("event_id", columns, StringComparer.Ordinal);
        Assert.Contains("programme_start_at", columns, StringComparer.Ordinal);
        Assert.Contains("reservation_id", columns, StringComparer.Ordinal);
    }

    [Fact]
    public void AReservationStillReachesTheServiceItRecordsByValue()
    {
        using CarinaDbContext context = Context();

        IReadOnlyList<string> columns = [.. context.Model
            .GetEntityTypes()
            .Single(entityType => entityType.GetTableName() == "reservation")
            .GetProperties()
            .Select(property => property.GetColumnName())];

        Assert.Contains("network_id", columns, StringComparer.Ordinal);
        Assert.Contains("service_id", columns, StringComparer.Ordinal);
        Assert.Contains("event_id", columns, StringComparer.Ordinal);
        Assert.Contains("programme_start_at", columns, StringComparer.Ordinal);
    }

    [Fact(DisplayName = "the quality tables are six, and none of them holds a key into another domain")]
    public void TheQualityTablesAreSixAndNoneOfThemHoldsAKeyIntoAnotherDomain()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [
                "quality_incident",
                "quality_session_measurement",
                "quality_signal_rollup",
                "quality_signal_sample",
                "quality_threshold",
                "quality_threshold_change",
            ],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Quality));

        Assert.Empty(context.Model
            .GetEntityTypes()
            .Where(entityType => entityType.GetTableName() is { } table && table.StartsWith("quality_", StringComparison.Ordinal))
            .SelectMany(entityType => entityType.GetForeignKeys()));
    }

    [Fact(DisplayName = "BR-ND-009: the notification tables are six and the only keys they hold run from a delivery to its event and its destination")]
    public void TheNotificationTablesAreSixAndNoneOfThemHoldsAKeyIntoAnotherDomain()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [
                "notification_delivery",
                "notification_destination",
                "notification_event",
                "notification_rule",
                "notification_settings",
                "notification_watch",
            ],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Notifications));

        Assert.Equal(
            [
                "notification_delivery -> notification_destination",
                "notification_delivery -> notification_event",
            ],
            context.Model
                .GetEntityTypes()
                .Where(entityType => entityType.GetTableName() is { } table && table.StartsWith("notification_", StringComparison.Ordinal))
                .SelectMany(entityType => entityType.GetForeignKeys())
                .Select(foreignKey => $"{foreignKey.DeclaringEntityType.GetTableName()} -> {foreignKey.PrincipalEntityType.GetTableName()}")
                .Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "what quality watches it reaches by value, so dropping its tables drags nothing away")]
    public void WhatQualityWatchesItReachesByValue()
    {
        using CarinaDbContext context = Context();

        IReadOnlyList<string> columns = [.. context.Model
            .GetEntityTypes()
            .Single(entityType => entityType.GetTableName() == "quality_signal_sample")
            .GetProperties()
            .Select(property => property.GetColumnName())];

        Assert.Contains("network_id", columns, StringComparer.Ordinal);
        Assert.Contains("service_id", columns, StringComparer.Ordinal);
        Assert.Contains("tuner_device_id", columns, StringComparer.Ordinal);
        Assert.Contains("session_id", columns, StringComparer.Ordinal);
        Assert.Contains("driver_instance_id", columns, StringComparer.Ordinal);
    }

    [Fact]
    public void WhatTheMigrationRecordsIsSevenTablesAndItsForeignKeysNeverLeaveIt()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [
                "migration_channel_proposal",
                "migration_detail",
                "migration_loss",
                "migration_rule_proposal",
                "migration_run",
                "migration_standing",
                "migration_tally",
            ],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Migration));

        IReadOnlyList<string> pointing = [.. context.Model
            .GetEntityTypes()
            .Where(entityType => entityType.GetTableName() is { } table
                && table.StartsWith("migration_", StringComparison.Ordinal))
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Select(key => $"{key.DeclaringEntityType.GetTableName()} -> {key.PrincipalEntityType.GetTableName()}")
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            [
                "migration_channel_proposal -> migration_run",
                "migration_detail -> migration_run",
                "migration_loss -> migration_run",
                "migration_rule_proposal -> migration_run",
                "migration_standing -> migration_run",
                "migration_tally -> migration_run",
            ],
            pointing);
    }

    [Fact(DisplayName = "where the watching got to reaches the recording by value, holding no key into the ledger")]
    public void WhereTheWatchingGotToReachesTheRecordingByValue()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["playback_position"],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Viewing));

        IEntityType position = context.Model
            .GetEntityTypes()
            .Single(entityType => entityType.GetTableName() == "playback_position");

        Assert.Empty(position.GetForeignKeys());
        Assert.Contains(
            "recording_id",
            position.GetProperties().Select(property => property.GetColumnName()),
            StringComparer.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-002: the segment tables are the learning data, the settings, the catalog, the versions of the model, the detections, the skip events, the seeks, the rounds of learning taken, the words heard and the letters of the sponsors seen, and the only keys among them are a stretch's into its entry and a detection's and a skip event's into their version")]
    public void TheSegmentTablesHoldNoKeyIntoAnotherDomain()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            [
                "segment_catalog_entry",
                "segment_catalog_occurrence",
                "segment_detection",
                "segment_extraction",
                "segment_heard_words",
                "segment_hearing",
                "segment_learning_data",
                "segment_learning_round",
                "segment_model_version",
                "segment_seek_event",
                "segment_settings",
                "segment_sighting",
                "segment_skip_event",
                "segment_sponsor_sighting",
            ],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Segments));

        Assert.Equal(
            [
                "segment_catalog_occurrence -> segment_catalog_entry",
                "segment_detection -> segment_model_version",
                "segment_skip_event -> segment_model_version",
            ],
            context.Model
                .GetEntityTypes()
                .SelectMany(entityType => entityType.GetForeignKeys())
                .Where(key => key.DeclaringEntityType.GetTableName()?.StartsWith("segment_", StringComparison.Ordinal) is true
                              || key.PrincipalEntityType.GetTableName()?.StartsWith("segment_", StringComparison.Ordinal) is true)
                .Select(key => $"{key.DeclaringEntityType.GetTableName()} -> {key.PrincipalEntityType.GetTableName()}"));
    }

    [Fact(DisplayName = "BR-BD-016: the data broadcast keeps one table, its settings, which holds no key and is held by none")]
    public void TheDataBroadcastKeepsOneTableWithNoKey()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["data_broadcast_settings"],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.DataBroadcast));
        Assert.DoesNotContain(
            context.Model.GetEntityTypes().SelectMany(entityType => entityType.GetForeignKeys()),
            key => key.DeclaringEntityType.GetTableName() == "data_broadcast_settings"
                   || key.PrincipalEntityType.GetTableName() == "data_broadcast_settings");
    }

    [Fact(DisplayName = "FR-001: the log keeps two tables, its lines and its settings, which hold no key and are held by none")]
    public void TheLogKeepsTwoTablesWithNoKey()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["log_line", "log_settings"],
            PersistenceBoundaryRules.TablesOf(context.Model, PersistenceFamily.Logs));
        Assert.DoesNotContain(
            context.Model.GetEntityTypes().SelectMany(entityType => entityType.GetForeignKeys()),
            key => key.DeclaringEntityType.GetTableName()?.StartsWith("log_", StringComparison.Ordinal) is true
                   || key.PrincipalEntityType.GetTableName()?.StartsWith("log_", StringComparison.Ordinal) is true);
    }

    [Theory(DisplayName = "the learning data reaches the recording it was taken from by value, not by key")]
    [InlineData("segment_extraction")]
    [InlineData("segment_learning_data")]
    [InlineData("segment_catalog_occurrence")]
    [InlineData("segment_detection")]
    [InlineData("segment_skip_event")]
    [InlineData("segment_seek_event")]
    [InlineData("segment_heard_words")]
    [InlineData("segment_hearing")]
    [InlineData("segment_sponsor_sighting")]
    [InlineData("segment_sighting")]
    public void TheLearningDataReachesTheRecordingByValue(string table)
    {
        using CarinaDbContext context = Context();

        IEntityType learning = context.Model.GetEntityTypes().Single(entityType => entityType.GetTableName() == table);

        Assert.Contains("recording_id", learning.GetProperties().Select(property => property.GetColumnName()), StringComparer.Ordinal);
        Assert.DoesNotContain(
            context.Model.GetEntityTypes().SelectMany(entityType => entityType.GetForeignKeys()),
            key => (key.DeclaringEntityType == learning || key.PrincipalEntityType == learning)
                   && key.Properties.Any(property => property.GetColumnName() == "recording_id"));
    }

    [Fact]
    public void WhatCouldNotBeMigratedIsNeverCountedByAnotherDomain()
    {
        using CarinaDbContext context = Context();

        Assert.DoesNotContain(
            context.Model.GetEntityTypes().SelectMany(entityType => entityType.GetForeignKeys()),
            key => key.DeclaringEntityType.GetTableName()?.StartsWith("migration_", StringComparison.Ordinal)
                != key.PrincipalEntityType.GetTableName()?.StartsWith("migration_", StringComparison.Ordinal));
    }

    private static ProbeDbContext Probe() => new(Options());

    private static CandidateChannel Candidate(int service, TuningParameters carrying)
        => CandidateChannel.Discover(
            CandidateChannelId.New(),
            new NetworkId(1),
            new ServiceId(service),
            carrying,
            At);

    private static ScanRunAttempt Attempt(TuningParameters carrying, SignalMeasurement measured)
        => ScanRunAttempt.Rehydrate(
            ScanRunAttemptId.New(),
            ScanRunId.New(),
            carrying,
            ScanAttemptOutcome.Succeeded,
            measured,
            null,
            null,
            At,
            At);

    private sealed class ProbeDbContext(DbContextOptions<CarinaDbContext> options) : CarinaDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ConventionProbe>();
        }
    }
}

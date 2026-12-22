using System.Globalization;

using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class ADetectionSaysWhichRulesDecidedItAndWhereItsProgrammeStartedMigrationTests
{
    private const string ScratchDatabase = "carina_detection_rules_version_test";

    private const string BeforeTheRulesHadAVersion = "20261220024746_AMeasurementSaysTheCoresItRanOn";

    private const string TheRulesHaveAVersion = "20261222085121_ADetectionSaysWhichRulesDecidedItAndWhereItsProgrammeStarted";

    private const string OtherColumns =
        "SELECT string_agg(table_name || '.' || column_name, ',' ORDER BY table_name, column_name) "
        + "FROM information_schema.columns WHERE table_schema = 'public' AND NOT (table_name = 'segment_detection' AND column_name IN ('rules_version', 'programme_from'))";

    private const string TheColumns =
        "SELECT count(*) FROM information_schema.columns WHERE table_name = 'segment_detection' AND column_name IN ('rules_version', 'programme_from')";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-CD-020: the migration adds the version of the rules and where the programme started and nothing else, a detection from before is of the version 0 and says no start, and going back takes only those away")]
    public async Task ADetectionFromBeforeIsOfTheVersionZero()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheRulesHadAVersion, Cancel);
        Guid before = Guid.NewGuid();

        await ExecuteAsync(
            $$"""
            INSERT INTO segment_model_version (number, state, by_hand, kinds, weights, station_offsets, series_offsets, thresholds, standardisation, trained_at)
            VALUES (1, 'Candidate', false, 4, '{}', '{}', '{}', '{}', '{}', timestamptz '2026-12-19T00:00:00Z');
            INSERT INTO segment_detection (recording_id, model_version, state, segments, cm_share, snaps, extraction_version, catalog_until, detected_at)
            VALUES ('{{before}}', 1, 'NothingFound', '[{"kind": "Programme", "startsAtSec": 0, "endsAtSec": 1800}]', 0, '[]', 2, timestamptz '2026-12-20T00:00:00Z', timestamptz '2026-12-20T00:00:00Z')
            """);
        string columns = await ScalarAsync(OtherColumns);

        await migrator.MigrateAsync(TheRulesHaveAVersion, Cancel);

        Assert.Equal("0 NULL", await ScalarAsync($"SELECT concat_ws(' ', rules_version, coalesce(programme_from::text, 'NULL')) FROM segment_detection WHERE recording_id = '{before}'"));
        Assert.Equal(columns, await ScalarAsync(OtherColumns));

        await migrator.MigrateAsync(BeforeTheRulesHadAVersion, Cancel);

        Assert.Equal("0", await ScalarAsync(TheColumns));
        Assert.Equal(columns, await ScalarAsync(OtherColumns));
        Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM segment_detection"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static string Scratch()
    {
        string connection = Environment.GetEnvironmentVariable(CarinaDbContextFactory.ConnectionStringVariable)
                            ?? throw new InvalidOperationException($"{CarinaDbContextFactory.ConnectionStringVariable} names the database the tests make theirs beside.");

        return new NpgsqlConnectionStringBuilder(connection) { Database = ScratchDatabase }.ConnectionString;
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using NpgsqlConnection connection = new(Scratch());
        await connection.OpenAsync(Cancel);
        await using NpgsqlCommand command = new(sql, connection);

        await command.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<string> ScalarAsync(string sql)
    {
        await using NpgsqlConnection connection = new(Scratch());
        await connection.OpenAsync(Cancel);
        await using NpgsqlCommand reading = new(sql, connection);

        return Convert.ToString(await reading.ExecuteScalarAsync(Cancel), CultureInfo.InvariantCulture) ?? string.Empty;
    }
}

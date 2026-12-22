using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Encodings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheQualityOfAnEncodeIsMeasuredMigrationTests
{
    private const string ScratchDatabase = "carina_encode_quality_measured_test";

    private const string BeforeTheQualityWasMeasured = "20261218094841_TheEncodeSettingsAreOneSet";

    private const string TheQualityIsMeasured = "20261219013751_TheQualityOfAnEncodeIsMeasured";

    private const string Defined = "timestamptz '2026-12-19 03:00:00+00'";

    private const string TablesAndColumns =
        "SELECT string_agg(table_name || '.' || column_name, ',' ORDER BY table_name, column_name) "
        + "FROM information_schema.columns WHERE table_schema = 'public' AND table_name <> 'encode_quality_measurement'";

    private const string TheTable = "SELECT count(*) FROM information_schema.tables WHERE table_name = 'encode_quality_measurement'";

    private static readonly Guid Profile = new("1a2b3c4d-5e6f-4071-8293-a4b5c6d7e8f9");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "the migration adds the table of measurements and nothing else, and going back takes only that table away and leaves every profile as it stood")]
    public async Task TheMigrationAddsTheTableOfMeasurementsAndNothingElse()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheQualityWasMeasured, Cancel);

        await RunAsync(
            $"""
            INSERT INTO encode_profile (id, label, codec, resolution, deinterlace, rate_factor, quantiser, defined_at)
            VALUES ('{Profile}', 'Standard', 'H265', 'AsSource', 'EveryField', 20, 26, {Defined})
            """);
        string before = await TextAsync(TablesAndColumns);

        await migrator.MigrateAsync(TheQualityIsMeasured, Cancel);
        await RunAsync(
            $"""
            INSERT INTO encode_quality_measurement (
                id, measured_at, ffmpeg_version, revision, encoder, codec, resolution, deinterlace, outcome,
                quantiser, first_delta, second_delta, size_ratio, seconds_per_minute)
            VALUES ('{Guid.NewGuid()}', {Defined}, '6.1', 1, 'Nvenc', 'H265', 'AsSource', 'EveryField', 'Measured', 23, -0.1, -0.2, 0.5, 9.5)
            """);

        Assert.Equal(1L, await CountAsync(TheTable));
        Assert.Equal(before, await TextAsync(TablesAndColumns));
        Assert.Equal(26L, await CountAsync($"SELECT quantiser::bigint FROM encode_profile WHERE id = '{Profile}'"));

        await migrator.MigrateAsync(BeforeTheQualityWasMeasured, Cancel);

        Assert.Equal(0L, await CountAsync(TheTable));
        Assert.Equal(before, await TextAsync(TablesAndColumns));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM encode_profile"));

        await migrator.MigrateAsync(TheQualityIsMeasured, Cancel);

        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM encode_quality_measurement"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static async Task RunAsync(string sql)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand running = new NpgsqlCommand(sql, connection);

        await running.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<long> CountAsync(string sql)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand reading = new NpgsqlCommand(sql, connection);

        return (long)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task<string> TextAsync(string sql)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand reading = new NpgsqlCommand(sql, connection);

        return (string)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task<NpgsqlConnection> OpenAsync()
    {
        NpgsqlConnection connection = new NpgsqlConnection(Scratch());
        await connection.OpenAsync(Cancel);

        return connection;
    }

    private static string Scratch()
    {
        string? configured = Environment.GetEnvironmentVariable(CarinaDbContextFactory.ConnectionStringVariable);

        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"DbIntegration tests need {CarinaDbContextFactory.ConnectionStringVariable} pointing at the compose db service.");
        }

        return new NpgsqlConnectionStringBuilder(configured) { Database = ScratchDatabase }.ConnectionString;
    }
}

using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Encodings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class AMeasurementSaysTheCoresItRanOnMigrationTests
{
    private const string ScratchDatabase = "carina_measurement_cores_test";

    private const string BeforeTheCoresWereKept = "20261219013751_TheQualityOfAnEncodeIsMeasured";

    private const string TheCoresAreKept = "20261220024746_AMeasurementSaysTheCoresItRanOn";

    private const string Measured = "timestamptz '2026-12-20 03:00:00+00'";

    private const string TheColumn =
        "SELECT count(*) FROM information_schema.columns WHERE table_name = 'encode_quality_measurement' AND column_name = 'cores'";

    private const string TheIndex =
        "SELECT count(*) FROM pg_indexes WHERE indexname = 'ix_encode_job_completed_ended' AND indexdef LIKE '%(ended_at)%' AND indexdef LIKE '%Completed%'";

    private const string OtherColumns =
        "SELECT string_agg(table_name || '.' || column_name, ',' ORDER BY table_name, column_name) "
        + "FROM information_schema.columns WHERE table_schema = 'public' AND NOT (table_name = 'encode_quality_measurement' AND column_name = 'cores')";

    private static readonly Guid Before = new("2b3c4d5e-6f70-4182-93a4-b5c6d7e8f901");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "the migration adds the cores of a measurement and the index of finished jobs and nothing else, a measurement from before says none, and going back takes only those away")]
    public async Task TheMigrationAddsTheCoresAndTheIndexAndNothingElse()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheCoresWereKept, Cancel);

        await RunAsync(Inserted(Before, string.Empty, string.Empty));
        string before = await TextAsync(OtherColumns);

        await migrator.MigrateAsync(TheCoresAreKept, Cancel);
        await RunAsync(Inserted(Guid.NewGuid(), ", cores", ", 4"));

        Assert.Equal(1L, await CountAsync(TheColumn));
        Assert.Equal(1L, await CountAsync(TheIndex));
        Assert.Equal(before, await TextAsync(OtherColumns));
        Assert.Equal(1L, await CountAsync($"SELECT count(*) FROM encode_quality_measurement WHERE id = '{Before}' AND cores IS NULL"));
        await Assert.ThrowsAsync<PostgresException>(() => RunAsync(Inserted(Guid.NewGuid(), ", cores", ", 0")));

        await migrator.MigrateAsync(BeforeTheCoresWereKept, Cancel);

        Assert.Equal(0L, await CountAsync(TheColumn));
        Assert.Equal(0L, await CountAsync(TheIndex));
        Assert.Equal(before, await TextAsync(OtherColumns));
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM encode_quality_measurement"));

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static string Inserted(Guid id, string column, string value)
        => $"""
            INSERT INTO encode_quality_measurement (
                id, measured_at, ffmpeg_version, revision, encoder, codec, resolution, deinterlace, outcome,
                quantiser, first_delta, second_delta, size_ratio, seconds_per_minute{column})
            VALUES ('{id}', {Measured}, '6.1', 1, 'Nvenc', 'H265', 'AsSource', 'EveryField', 'Measured', 23, -0.1, -0.2, 0.5, 9.5{value})
            """;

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

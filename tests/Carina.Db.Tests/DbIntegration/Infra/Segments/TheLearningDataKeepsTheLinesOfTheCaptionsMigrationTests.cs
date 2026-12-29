using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheLearningDataKeepsTheLinesOfTheCaptionsMigrationTests
{
    private const string ScratchDatabase = "carina_learning_data_caption_lines_test";

    private const string BeforeTheLines = "20261227123921_TheSponsorLettersSeenAreKept";

    private const int Presence = 6;

    private const int Lines = 7;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-CD-038: once the migration is in caption lines are kept beside the data kept before, and going back lets go of the lines alone")]
    public async Task CaptionLinesAreKeptOnceTheMigrationIsIn()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);

        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheLines, Cancel);

        await using (NpgsqlConnection before = await OpenAsync())
        {
            await KeepAsync(before, Presence);
            Assert.Equal("ck_segment_learning_data_kind", await RefusedAsync(before, Lines));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection forward = await OpenAsync())
        {
            await KeepAsync(forward, Lines);
            Assert.Equal([Presence, Lines], await KindsAsync(forward));
            Assert.Equal("ck_segment_learning_data_kind", await RefusedAsync(forward, Lines + 1));
        }

        await migrator.MigrateAsync(BeforeTheLines, Cancel);

        await using (NpgsqlConnection back = await OpenAsync())
        {
            Assert.Equal([Presence], await KindsAsync(back));
            Assert.Equal("ck_segment_learning_data_kind", await RefusedAsync(back, Lines));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);
        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static async Task<List<int>> KindsAsync(NpgsqlConnection connection)
    {
        await using NpgsqlCommand reading = new("SELECT kind::int FROM segment_learning_data ORDER BY kind", connection);
        await using NpgsqlDataReader rows = await reading.ExecuteReaderAsync(Cancel);
        List<int> kinds = [];

        while (await rows.ReadAsync(Cancel))
        {
            kinds.Add(rows.GetInt32(0));
        }

        return kinds;
    }

    private static async Task<string?> RefusedAsync(NpgsqlConnection connection, int kind)
    {
        try
        {
            await KeepAsync(connection, kind);

            return null;
        }
        catch (PostgresException refused)
        {
            return refused.ConstraintName;
        }
    }

    private static async Task KeepAsync(NpgsqlConnection connection, int kind)
    {
        await using NpgsqlCommand writing = new(
            """
            INSERT INTO segment_learning_data (recording_id, kind, chunk, bytes, version_number, version_origin, written_at)
            VALUES (gen_random_uuid(), @kind, 0, '\x01'::bytea, 2, 'RecordingFile', timestamptz '2026-10-01 12:00:00+00')
            """,
            connection);
        writing.Parameters.AddWithValue("kind", kind);

        await writing.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<NpgsqlConnection> OpenAsync()
    {
        NpgsqlConnection connection = new(Scratch());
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

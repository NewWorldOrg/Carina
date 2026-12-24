using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Encodings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class ChaptersAreDecidedWhenTheirDetectionWasBegunMigrationTests
{
    private const string ScratchDatabase = "carina_chapters_decided_at_rollback_test";

    private const string BeforeTheDetectionsInstantWasKept = "20261223031844_LearningAnswersOnlyTheOpeningsAndEndingsTheRulesLeaveOpen";

    private const string Queued = "timestamptz '2026-12-23 03:00:00+00'";

    private const string Started = "timestamptz '2026-12-23 03:00:05+00'";

    private const string Made = "timestamptz '2026-12-23 03:30:00+00'";

    private static readonly Guid Profile = new("4d5e6f70-8192-4a3b-b4c5-d6e7f8091a2b");

    private static readonly Guid Destination = new("5e6f7081-92a3-4b4c-85d6-e7f8091a2b3c");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-CD-010: chapters decided before their job started are kept, moved to its start when the ledger goes back, and left there when it goes forward again; chapters decided later and jobs without any are untouched")]
    public async Task ChaptersDecidedBeforeTheirJobStartedAreMovedToItsStartOnTheWayBack()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);

        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection writing = await OpenAsync())
        {
            await RunAsync(
                writing,
                $"""
                INSERT INTO encode_profile (id, label, codec, resolution, deinterlace, rate_factor, quantiser, defined_at)
                VALUES ('{Profile}', 'Viewing', 'H264', 'AsSource', 'Leave', 23, 24, {Queued});
                INSERT INTO encode_destination (id, label, output_root, default_profile_id, defined_at)
                VALUES ('{Destination}', 'Shelf', 'encodes', '{Profile}', {Queued});
                {Job(1, $"'Segments', 'Marked', 0.2, {Started} - interval '1 day', 1")};
                {Job(2, $"'Segments', 'Marked', 0.2, {Made}, 1")};
                {Job(3, "NULL, NULL, NULL, NULL, NULL")};
                """);

            Assert.Equal("-86400,1795,none", await DecidedAsync(writing));
        }

        await migrator.MigrateAsync(BeforeTheDetectionsInstantWasKept, Cancel);

        await using (NpgsqlConnection reading = await OpenAsync())
        {
            Assert.Equal("0,1795,none", await DecidedAsync(reading));
            PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
                () => RunAsync(reading, $"UPDATE encode_job SET chapters_decided_at = {Queued} WHERE chapters_decided_at IS NOT NULL"));
            Assert.Equal("ck_encode_job_chapters", refused.ConstraintName);
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using NpgsqlConnection forward = await OpenAsync();

        Assert.Equal("0,1795,none", await DecidedAsync(forward));
        await RunAsync(forward, $"UPDATE encode_job SET chapters_decided_at = {Queued} WHERE chapters_decided_at IS NOT NULL");
        Assert.Equal("-5,-5,none", await DecidedAsync(forward));
    }

    private static string Job(int number, string chapters)
    {
        Guid recording = new($"00000000-0000-4000-9000-00000000000{number}");

        return $"""
            INSERT INTO encode_job (
                id, recording_id, profile_id, destination_id, output_root, status, attempt, queued_at, started_at, ended_at, artefact_name,
                chapters_detector, chapters_verdict, chapters_break_share, chapters_decided_at, chapters_model_version)
            VALUES
                ('00000000-0000-4000-8000-00000000000{number}', '{recording}', '{Profile}', '{Destination}', 'encodes', 'Completed', 1,
                 {Queued}, {Started}, {Made}, '{recording:N}.{Profile:N}.mp4', {chapters})
            """;
    }

    private static async Task<string> DecidedAsync(NpgsqlConnection connection)
    {
        await using NpgsqlCommand reading = new NpgsqlCommand(
            "SELECT string_agg(coalesce(extract(epoch FROM chapters_decided_at - started_at)::int::text, 'none'), ',' ORDER BY id) FROM encode_job",
            connection);

        return (string)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand running = new NpgsqlCommand(sql, connection);

        await running.ExecuteNonQueryAsync(Cancel);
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

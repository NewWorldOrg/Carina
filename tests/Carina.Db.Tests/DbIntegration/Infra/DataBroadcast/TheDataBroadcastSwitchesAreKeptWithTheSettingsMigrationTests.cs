using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.DataBroadcast;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheDataBroadcastSwitchesAreKeptWithTheSettingsMigrationTests
{
    private const string ScratchDatabase = "carina_data_broadcast_switches_migration_test";

    private const string BeforeTheSwitches = "20261112182442_ANoticeCanBeSentToABrowser";

    private const string WhereTheReceiverIs = "INSERT INTO data_broadcast_settings (id, postal_code, prefecture, changed_at) VALUES (1, '0000000', 13, timestamptz '2026-10-23 12:00:00+00')";

    private const string TheSwitches =
        "SELECT opens_automatically::text || ' ' || allows_communication::text || ' ' || hands_the_receiver_id::text || ' ' || allows_hybridcast::text || ' ' || plays_sounds::text FROM data_broadcast_settings";

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "BR-BD-016: where the receiver is, registered before the switches were kept, comes through with every switch at its default and nobody having switched")]
    public async Task ARowRegisteredBeforeComesThroughAtTheDefaults()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);

        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeTheSwitches, Cancel);

        await using (NpgsqlConnection before = await OpenAsync())
        {
            await RunAsync(before, WhereTheReceiverIs);
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection after = await OpenAsync())
        {
            Assert.Equal("false false false false true", await ScalarAsync(after, TheSwitches));
            Assert.Equal("nobody switched", await ScalarAsync(after, "SELECT coalesce(switches_changed_at::text, 'nobody switched') FROM data_broadcast_settings"));
            Assert.Equal("0000000 13", await ScalarAsync(after, "SELECT postal_code || ' ' || prefecture::text FROM data_broadcast_settings"));
        }

        await context.Database.EnsureDeletedAsync(Cancel);
    }

    [Fact(DisplayName = "BR-BD-016: going back to before the switches were kept takes the switches away and leaves where the receiver is")]
    public async Task GoingBackTakesTheSwitchesAway()
    {
        await using CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);

        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);

        await using (NpgsqlConnection forward = await OpenAsync())
        {
            await RunAsync(forward, WhereTheReceiverIs);
            await RunAsync(forward, "UPDATE data_broadcast_settings SET allows_communication = TRUE, plays_sounds = FALSE, switches_changed_at = now()");
        }

        await migrator.MigrateAsync(BeforeTheSwitches, Cancel);

        await using (NpgsqlConnection back = await OpenAsync())
        {
            Assert.Equal(
                "changed_at id postal_code prefecture",
                await ScalarAsync(back, "SELECT string_agg(column_name::text, ' ' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'data_broadcast_settings'"));
            Assert.Equal("0000000 13", await ScalarAsync(back, "SELECT postal_code || ' ' || prefecture::text FROM data_broadcast_settings"));
        }

        await migrator.MigrateAsync(cancellationToken: Cancel);
        await context.Database.EnsureDeletedAsync(Cancel);
    }

    private static async Task<string> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand reading = new(sql, connection);

        return (string)(await reading.ExecuteScalarAsync(Cancel))!;
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand running = new(sql, connection);

        await running.ExecuteNonQueryAsync(Cancel);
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

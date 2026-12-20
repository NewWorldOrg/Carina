using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Encodings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class TheEncodeSettingsAreOneSetMigrationTests
{
    private const string ScratchDatabase = "carina_encode_settings_one_set_test";

    private const string BeforeTheSettingsWereOneSet = "20261216030347_AReservationSaysWhyItEndedWithoutARecording";

    private const string Earlier = "timestamptz '2026-12-01 03:00:00+00'";

    private const string Later = "timestamptz '2026-12-02 03:00:00+00'";

    private const string Chosen = "SELECT concat_ws(',', codec, encoder, resolution, deinterlace, output_root) FROM encode_auto_run WHERE id = 1";

    private static readonly Guid Viewing = new("1a2b3c4d-5e6f-4071-8293-a4b5c6d7e8f9");

    private static readonly Guid Keeping = new("2b3c4d5e-6f70-4182-93a4-b5c6d7e8f901");

    private static readonly Guid Smaller = new("4d5e6f70-8192-43a4-b5c6-d7e8f9012345");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "a settled machine takes on what its newest destination still offered and that destination's profile say, with the encoder left to the machine, and keeps its switch and its cap")]
    public async Task ASettledMachineTakesOnWhatItsNewestOfferedDestinationSays()
    {
        await using CarinaDbContext context = await BeforeAsync();
        IMigrator migrator = context.GetService<IMigrator>();

        await RunAsync(
            $"""
            INSERT INTO encode_profile (id, label, codec, resolution, deinterlace, rate_factor, quantiser, defined_at)
            VALUES ('{Viewing}', 'Viewing', 'H264', 'AsSource', 'Leave', 23, 24, {Earlier}),
                   ('{Keeping}', 'Keeping', 'H265', 'FullHd', 'EveryField', 21, 25, {Earlier}),
                   ('{Smaller}', 'Smaller', 'H264', 'Hd', 'EveryFrame', 23, 24, {Earlier});
            INSERT INTO encode_destination (id, label, output_root, default_profile_id, defined_at, retired_at)
            VALUES ('{Guid.NewGuid()}', 'Shelf', 'encodes', '{Viewing}', {Earlier}, NULL),
                   ('{Guid.NewGuid()}', 'Spare shelf', 'spare', '{Keeping}', {Later}, NULL),
                   ('{Guid.NewGuid()}', 'Gone', 'gone', '{Smaller}', {Later}, {Later});
            INSERT INTO encode_auto_run (id, automatically, most_cores, updated_at) VALUES (1, false, 5, {Earlier});
            """);

        await migrator.MigrateAsync(cancellationToken: Cancel);

        Assert.Equal("H265,Auto,FullHd,EveryField,spare", await ReadAsync(Chosen));
        Assert.Equal("false,5", await ReadAsync("SELECT concat_ws(',', automatically::text, most_cores) FROM encode_auto_run WHERE id = 1"));
        Assert.Equal("3,3", await ReadAsync("SELECT concat_ws(',', (SELECT count(*) FROM encode_profile), (SELECT count(*) FROM encode_destination))"));
    }

    [Fact(DisplayName = "a settled machine with no destination still offered chooses nothing, and a machine nobody settled gains no row")]
    public async Task AMachineWithNothingOfferedChoosesNothing()
    {
        await using CarinaDbContext context = await BeforeAsync();
        IMigrator migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(cancellationToken: Cancel);
        string unsettled = await ReadAsync("SELECT count(*)::text FROM encode_auto_run");
        await migrator.MigrateAsync(BeforeTheSettingsWereOneSet, Cancel);
        await RunAsync($"INSERT INTO encode_auto_run (id, automatically, most_cores, updated_at) VALUES (1, true, 2, {Earlier})");
        await migrator.MigrateAsync(cancellationToken: Cancel);

        Assert.Equal("0", unsettled);
        Assert.Equal(string.Empty, await ReadAsync(Chosen));
    }

    [Fact(DisplayName = "a writer from before the change still settles the switch and the cap after it, on a row and on none")]
    public async Task AWriterFromBeforeTheChangeStillSettles()
    {
        const string AsBefore =
            """
            INSERT INTO encode_auto_run (id, automatically, most_cores, updated_at)
            VALUES (1, {0}, {1}, now())
            ON CONFLICT (id) DO UPDATE SET automatically = EXCLUDED.automatically, most_cores = EXCLUDED.most_cores, updated_at = EXCLUDED.updated_at
            """;
        await using CarinaDbContext context = await BeforeAsync();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);

        await RunAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, AsBefore, "true", 2));
        await RunAsync("UPDATE encode_auto_run SET codec = 'H264', encoder = 'Software'");
        await RunAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, AsBefore, "false", 4));

        Assert.Equal("false,4", await ReadAsync("SELECT concat_ws(',', automatically::text, most_cores) FROM encode_auto_run WHERE id = 1"));
        Assert.Equal("H264,Software", await ReadAsync(Chosen));
    }

    [Fact(DisplayName = "a ledger goes back to before the settings were one set and forward again, keeping its switch, its cap, its profiles and its destinations")]
    public async Task ALedgerGoesBackAndForwardAgain()
    {
        await using CarinaDbContext context = await BeforeAsync();
        IMigrator migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Cancel);
        await RunAsync(
            $"""
            INSERT INTO encode_profile (id, label, codec, resolution, deinterlace, rate_factor, quantiser, defined_at)
            VALUES ('{Viewing}', 'Viewing', 'H264', 'Hd', 'Leave', 23, 24, {Earlier});
            INSERT INTO encode_destination (id, label, output_root, default_profile_id, defined_at)
            VALUES ('{Guid.NewGuid()}', 'Shelf', 'encodes', '{Viewing}', {Earlier});
            INSERT INTO encode_auto_run (id, automatically, most_cores, updated_at, codec, encoder, resolution, deinterlace, output_root)
            VALUES (1, false, 3, {Earlier}, 'H265', 'Nvenc', 'FullHd', 'EveryField', 'spare');
            """);

        await migrator.MigrateAsync(BeforeTheSettingsWereOneSet, Cancel);
        string columns = await ReadAsync(
            "SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'encode_auto_run'");
        await migrator.MigrateAsync(cancellationToken: Cancel);

        Assert.Equal("automatically,id,most_cores,updated_at", columns);
        Assert.Equal("false,3", await ReadAsync("SELECT concat_ws(',', automatically::text, most_cores) FROM encode_auto_run WHERE id = 1"));
        Assert.Equal("H264,Auto,Hd,Leave,encodes", await ReadAsync(Chosen));
    }

    private static async Task<CarinaDbContext> BeforeAsync()
    {
        CarinaDbContext context = CarinaDbContextFactory.Create(Scratch());
        await context.Database.EnsureDeletedAsync(Cancel);
        await context.GetService<IMigrator>().MigrateAsync(BeforeTheSettingsWereOneSet, Cancel);

        return context;
    }

    private static async Task RunAsync(string sql)
    {
        await using NpgsqlConnection connection = await OpenAsync();
        await using NpgsqlCommand running = new NpgsqlCommand(sql, connection);

        await running.ExecuteNonQueryAsync(Cancel);
    }

    private static async Task<string> ReadAsync(string sql)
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

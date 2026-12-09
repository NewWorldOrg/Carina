using Carina.Infrastructure.Persistence.Configurations;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Logs;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class LogsSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    private const string Written = "timestamptz '2031-03-04 12:00:00+00'";

    [Fact(DisplayName = "FR-001: the migrated line table holds the number, when it was written, the source, the level, the category, the text, the exception, the subjects, and the bytes the indents of its later lines add, worked out as it is written")]
    public async Task TheMigratedLineTableHoldsItsColumns()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        Assert.Equal(
            "category:text:NO exception:text:YES id:bigint:NO indent_bytes:bigint:NO level:text:NO message:text:NO source:text:NO subjects:jsonb:YES written_at:timestamp with time zone:NO",
            await ScalarAsync(connection, $"SELECT string_agg(column_name::text || ':' || data_type || ':' || is_nullable, ' ' ORDER BY column_name) FROM information_schema.columns WHERE table_name = '{LogLineConfiguration.TableName}'"));
        Assert.Equal(
            "ALWAYS",
            await ScalarAsync(connection, $"SELECT is_generated FROM information_schema.columns WHERE table_name = '{LogLineConfiguration.TableName}' AND column_name = 'indent_bytes'"));
        Assert.Equal(
            "YES BY DEFAULT",
            await ScalarAsync(connection, $"SELECT is_identity || ' ' || identity_generation FROM information_schema.columns WHERE table_name = '{LogLineConfiguration.TableName}' AND column_name = 'id'"));
    }

    [Fact(DisplayName = "FR-001, FR-004: the line table is read newest first by the time a line was written, by level, and by the subjects it names")]
    public async Task TheLineTableIsIndexedForReading()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        Assert.Equal(
            string.Join(
                " | ",
                new[]
                {
                    $"{LogLineConfiguration.WrittenAtIndexName}: CREATE INDEX {LogLineConfiguration.WrittenAtIndexName} ON public.log_line USING btree (written_at DESC, id DESC)",
                    $"{LogLineConfiguration.LevelIndexName}: CREATE INDEX {LogLineConfiguration.LevelIndexName} ON public.log_line USING btree (level, id DESC)",
                    $"{LogLineConfiguration.SubjectsIndexName}: CREATE INDEX {LogLineConfiguration.SubjectsIndexName} ON public.log_line USING gin (subjects)",
                    "pk_log_line: CREATE UNIQUE INDEX pk_log_line ON public.log_line USING btree (id)",
                }.Order(StringComparer.Ordinal)),
            await ScalarAsync(connection, $"SELECT string_agg(indexname || ': ' || indexdef, ' | ' ORDER BY indexname) FROM pg_indexes WHERE tablename = '{LogLineConfiguration.TableName}'"));
    }

    [Theory(DisplayName = "FR-001: the line table takes the names of the sources and the levels and nothing else")]
    [InlineData("'Api', 'Information'", null)]
    [InlineData("'Driver', 'Warning'", null)]
    [InlineData("'Api', 'Error'", null)]
    [InlineData("'Driver', 'Critical'", null)]
    [InlineData("'Vela', 'Information'", LogLineConfiguration.SourceCheck)]
    [InlineData("'api', 'Information'", LogLineConfiguration.SourceCheck)]
    [InlineData("'1', 'Information'", LogLineConfiguration.SourceCheck)]
    [InlineData("'Api', 'Debug'", LogLineConfiguration.LevelCheck)]
    [InlineData("'Api', 'Trace'", LogLineConfiguration.LevelCheck)]
    [InlineData("'Api', 'WARN'", LogLineConfiguration.LevelCheck)]
    [InlineData("'Api', '2'", LogLineConfiguration.LevelCheck)]
    public async Task TheLineTableTakesTheNamesOfTheSourcesAndTheLevels(string values, string? refusedBy)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await RunAsync(connection, $"DELETE FROM {LogLineConfiguration.TableName}");
        string inserting = $"INSERT INTO {LogLineConfiguration.TableName} (written_at, source, level, category, message) VALUES ({Written}, {values}, 'Made.Up', 'A made-up line.')";

        if (refusedBy is null)
        {
            await RunAsync(connection, inserting);

            Assert.Equal("1", await ScalarAsync(connection, $"SELECT count(*) FROM {LogLineConfiguration.TableName}"));

            return;
        }

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, inserting));

        Assert.Equal((PostgresErrorCodes.CheckViolation, refusedBy), (refused.SqlState, refused.ConstraintName));
    }

    [Fact(DisplayName = "FR-007, FR-002: the migrated settings table holds one row, named by whoever writes it, of the days the lines are kept, none by default, and of the driver's boot and line read up to and of the earlier boot and line read up to, none by default")]
    public async Task TheMigratedSettingsTableHoldsTheDaysKept()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await RunAsync(connection, $"DELETE FROM {LogSettingsConfiguration.TableName}");
        await RunAsync(connection, $"INSERT INTO {LogSettingsConfiguration.TableName} (id) VALUES (1)");

        Assert.Equal(
            "driver_boot_id:text:YES driver_earlier_boot_id:text:YES driver_earlier_seq:bigint:NO driver_seq:bigint:NO id:integer:NO retention_days:integer:YES",
            await ScalarAsync(connection, $"SELECT string_agg(column_name::text || ':' || data_type || ':' || is_nullable, ' ' ORDER BY column_name) FROM information_schema.columns WHERE table_name = '{LogSettingsConfiguration.TableName}'"));
        Assert.Equal(
            "1 none none 0 none 0",
            await ScalarAsync(connection, $"SELECT id::text || ' ' || coalesce(retention_days::text, 'none') || ' ' || coalesce(driver_boot_id, 'none') || ' ' || driver_seq::text || ' ' || coalesce(driver_earlier_boot_id, 'none') || ' ' || driver_earlier_seq::text FROM {LogSettingsConfiguration.TableName}"));
        Assert.Equal(
            "none",
            await ScalarAsync(connection, $"SELECT coalesce(column_default, 'none') FROM information_schema.columns WHERE table_name = '{LogSettingsConfiguration.TableName}' AND column_name = 'id'"));
    }

    [Theory(DisplayName = "FR-007: the migrated settings table keeps one row of 7, 30, 90, 180 or 365 days, or none")]
    [InlineData("1, NULL", null)]
    [InlineData("1, 7", null)]
    [InlineData("1, 30", null)]
    [InlineData("1, 90", null)]
    [InlineData("1, 180", null)]
    [InlineData("1, 365", null)]
    [InlineData("2, NULL", LogSettingsConfiguration.SingleRowCheck)]
    [InlineData("1, 0", LogSettingsConfiguration.RetentionCheck)]
    [InlineData("1, 1", LogSettingsConfiguration.RetentionCheck)]
    [InlineData("1, 366", LogSettingsConfiguration.RetentionCheck)]
    [InlineData("1, -7", LogSettingsConfiguration.RetentionCheck)]
    public async Task TheMigratedSettingsTableKeepsWhatItCanHold(string values, string? refusedBy)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await RunAsync(connection, $"DELETE FROM {LogSettingsConfiguration.TableName}");
        string inserting = $"INSERT INTO {LogSettingsConfiguration.TableName} (id, retention_days) VALUES ({values})";

        if (refusedBy is null)
        {
            await RunAsync(connection, inserting);

            Assert.Equal("1", await ScalarAsync(connection, $"SELECT count(*) FROM {LogSettingsConfiguration.TableName}"));

            return;
        }

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, inserting));

        Assert.Equal((PostgresErrorCodes.CheckViolation, refusedBy), (refused.SqlState, refused.ConstraintName));
    }

    [Fact(DisplayName = "FR-001: the log tables hold no foreign key and none points at them")]
    public async Task TheLogTablesHoldNoForeignKey()
    {
        await using NpgsqlConnection connection = await database.OpenAsync();

        Assert.Equal(
            "0",
            await ScalarAsync(connection, $"SELECT count(*) FROM pg_constraint WHERE contype = 'f' AND (conrelid IN ('{LogLineConfiguration.TableName}'::regclass, '{LogSettingsConfiguration.TableName}'::regclass) OR confrelid IN ('{LogLineConfiguration.TableName}'::regclass, '{LogSettingsConfiguration.TableName}'::regclass))"));
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand running = new(sql, connection);

        await running.ExecuteNonQueryAsync();
    }

    private static async Task<string> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand reading = new(sql, connection);

        return Convert.ToString(await reading.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture)!;
    }
}

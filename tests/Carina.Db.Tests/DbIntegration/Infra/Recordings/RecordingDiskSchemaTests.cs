using System.Globalization;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Recordings;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class RecordingDiskSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>, IAsyncLifetime
{
    public async Task InitializeAsync() => await RunAsync("DELETE FROM recording_disk");

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact(DisplayName = "the table of disks keeps a name, the folder the driver last answered, the two switches and when it changed")]
    public async Task TheColumnsAreTheOnesTheDesignNames()
        => Assert.Equal(
            "name character varying(64) NOT NULL, "
            + "folder character varying(255) NULL, "
            + "in_use boolean NOT NULL, "
            + "fixed boolean NOT NULL DEFAULT false, "
            + "changed_at timestamp with time zone NOT NULL",
            await ScalarAsync(
                """
                SELECT string_agg(
                    column_name || ' ' || data_type
                    || coalesce('(' || character_maximum_length || ')', '')
                    || CASE is_nullable WHEN 'YES' THEN ' NULL' ELSE ' NOT NULL' END
                    || coalesce(' DEFAULT ' || column_default, ''),
                    ', ' ORDER BY ordinal_position)
                FROM information_schema.columns
                WHERE table_name = 'recording_disk'
                """));

    [Fact(DisplayName = "a disk is found by its name, a folder belongs to one disk, and one disk at most is the fixed one")]
    public async Task TheKeysAreTheOnesTheDesignNames()
        => Assert.Equal(
            "CREATE UNIQUE INDEX pk_recording_disk ON public.recording_disk USING btree (name); "
            + "CREATE UNIQUE INDEX ux_recording_disk_fixed ON public.recording_disk USING btree (fixed) WHERE fixed; "
            + "CREATE UNIQUE INDEX ux_recording_disk_folder ON public.recording_disk USING btree (folder)",
            await ScalarAsync(
                "SELECT string_agg(indexdef, '; ' ORDER BY indexname) FROM pg_indexes WHERE tablename = 'recording_disk'"));

    [Fact(DisplayName = "no key leaves the table of disks or reaches into it, so a recording keeps naming a disk whose row is gone")]
    public async Task NoKeyLeavesOrReachesTheTable()
        => Assert.Equal(
            "0",
            await ScalarAsync(
                """
                SELECT count(*) FROM pg_constraint
                WHERE contype = 'f' AND 'recording_disk'::regclass IN (conrelid, confrelid)
                """));

    [Theory(DisplayName = "the table refuses a name that could be read as a path")]
    [InlineData("''")]
    [InlineData("'.'")]
    [InlineData("' shelf'")]
    [InlineData("'shelf '")]
    [InlineData("'shelf/a'")]
    [InlineData("'shelf' || chr(92) || 'a'")]
    [InlineData("'shelf..a'")]
    public async Task ANameThatCouldBeReadAsAPathIsRefused(string name)
    {
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync($"INSERT INTO recording_disk (name, folder, in_use, changed_at) VALUES ({name}, NULL, false, now())"));

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, "ck_recording_disk_name"),
            (refused.SqlState, refused.ConstraintName));
    }

    [Fact(DisplayName = "new recordings are not fixed to a disk that is switched off")]
    public async Task ADiskSwitchedOffIsNotTheFixedOne()
    {
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync("INSERT INTO recording_disk (name, in_use, fixed, changed_at) VALUES ('shelf-a', false, true, now())"));

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, "ck_recording_disk_fixed"),
            (refused.SqlState, refused.ConstraintName));
    }

    [Fact(DisplayName = "a second disk is not fixed while one is, and any number are not fixed")]
    public async Task OneDiskAtMostIsTheFixedOne()
    {
        await RunAsync(
            """
            INSERT INTO recording_disk (name, in_use, fixed, changed_at) VALUES
                ('shelf-a', true, true, now()), ('shelf-b', true, false, now()), ('shelf-c', false, false, now())
            """);

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync("UPDATE recording_disk SET fixed = true WHERE name = 'shelf-b'"));

        Assert.Equal(
            (PostgresErrorCodes.UniqueViolation, "ux_recording_disk_fixed"),
            (refused.SqlState, refused.ConstraintName));
    }

    [Fact(DisplayName = "a folder is kept against one disk only, and any number of disks have none")]
    public async Task AFolderBelongsToOneDisk()
    {
        await RunAsync(
            """
            INSERT INTO recording_disk (name, folder, in_use, changed_at) VALUES
                ('shelf-a', 'shelf', false, now()), ('primary', NULL, true, now()), ('bulk', NULL, true, now())
            """);

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync("INSERT INTO recording_disk (name, folder, in_use, changed_at) VALUES ('shelf-b', 'shelf', false, now())"));

        Assert.Equal(
            (PostgresErrorCodes.UniqueViolation, "ux_recording_disk_folder"),
            (refused.SqlState, refused.ConstraintName));
    }

    private async Task RunAsync(string sql)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);

        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> ScalarAsync(string query)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(query, connection);

        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}

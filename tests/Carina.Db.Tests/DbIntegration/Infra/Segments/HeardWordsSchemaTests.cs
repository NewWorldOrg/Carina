using System.Globalization;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class HeardWordsSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    [Fact(DisplayName = "BR-CD-032: what was heard is kept by recording, place and model, and the end of a hearing by recording")]
    public async Task TheKeysAreTheOnesReadBy()
    {
        Assert.Equal(
            "(recording_id, starts, ends, model) (recording_id)",
            await ScalarAsync(
                """
                SELECT string_agg(substring(indexdef FROM '\(.*\)'), ' ' ORDER BY tablename)
                FROM pg_indexes WHERE tablename IN ('segment_heard_words', 'segment_hearing')
                """));
        Assert.Equal(
            "0",
            await ScalarAsync("SELECT count(*) FROM pg_constraint WHERE contype = 'f' AND conrelid IN ('segment_heard_words'::regclass, 'segment_hearing'::regclass)"));
    }

    [Theory(DisplayName = "the table of what was heard refuses a place outside the recording or running backwards, and a model without a name")]
    [InlineData("starts", "interval '-1 second'", "ck_segment_heard_words_place")]
    [InlineData("ends", "interval '600 seconds'", "ck_segment_heard_words_place")]
    [InlineData("model", "''", "ck_segment_heard_words_model")]
    public async Task TheWordsRefuseWhatDoesNotHold(string column, string value, string constraint)
        => await RefusesAsync(
            "segment_heard_words",
            new(StringComparer.Ordinal)
            {
                ["recording_id"] = $"'{Guid.NewGuid()}'",
                ["starts"] = "interval '600 seconds'",
                ["ends"] = "interval '615 seconds'",
                ["model"] = "'a-model'",
                ["text"] = "''",
                ["heard_at"] = "now()",
                [column] = value,
            },
            constraint);

    [Theory(DisplayName = "the table of hearings refuses rules without a number, a model without a name, words heard after the end, and fewer than no places failed")]
    [InlineData("rules_version", "0", "ck_segment_hearing_rules_version")]
    [InlineData("model", "''", "ck_segment_hearing_model")]
    [InlineData("words_at", "now() + interval '1 second'", "ck_segment_hearing_words_at")]
    [InlineData("failed_places", "-1", "ck_segment_hearing_failed_places")]
    public async Task TheHearingsRefuseWhatDoesNotHold(string column, string value, string constraint)
        => await RefusesAsync(
            "segment_hearing",
            new(StringComparer.Ordinal)
            {
                ["recording_id"] = $"'{Guid.NewGuid()}'",
                ["rules_version"] = "1",
                ["model"] = "'a-model'",
                ["words_at"] = "NULL",
                ["finished_at"] = "now()",
                ["detected_at"] = "now()",
                ["failed_places"] = "0",
                [column] = value,
            },
            constraint);

    private async Task RefusesAsync(string table, Dictionary<string, string> row, string constraint)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand($"INSERT INTO {table} ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})", connection);

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (refused.SqlState, refused.ConstraintName));
    }

    private async Task<string?> ScalarAsync(string query)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand(query, connection);

        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}

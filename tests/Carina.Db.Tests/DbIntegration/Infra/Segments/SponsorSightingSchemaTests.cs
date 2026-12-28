using System.Globalization;

using Npgsql;

namespace Carina.Db.Tests.DbIntegration.Infra.Segments;

[Collection(ConnectionEnvironmentCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SponsorSightingSchemaTests(MigratedScratchDatabase database)
    : IClassFixture<MigratedScratchDatabase>
{
    [Fact(DisplayName = "BR-CD-037: what was seen is kept by recording, place and version of the reader, and the end of a look by recording")]
    public async Task TheKeysAreTheOnesReadBy()
    {
        Assert.Equal(
            "(recording_id) (recording_id, starts, ends, reader_version)",
            await ScalarAsync(
                """
                SELECT string_agg(substring(indexdef FROM '\(.*\)'), ' ' ORDER BY tablename)
                FROM pg_indexes WHERE tablename IN ('segment_sponsor_sighting', 'segment_sighting')
                """));
        Assert.Equal(
            "0",
            await ScalarAsync("SELECT count(*) FROM pg_constraint WHERE contype = 'f' AND conrelid IN ('segment_sponsor_sighting'::regclass, 'segment_sighting'::regclass)"));
    }

    [Theory(DisplayName = "the table of what was seen refuses a place outside the recording or running backwards, and a reader without a number")]
    [InlineData("starts", "interval '-1 second'", "ck_segment_sponsor_sighting_place")]
    [InlineData("ends", "interval '600 seconds'", "ck_segment_sponsor_sighting_place")]
    [InlineData("reader_version", "0", "ck_segment_sponsor_sighting_reader_version")]
    public async Task ThePlacesRefuseWhatDoesNotHold(string column, string value, string constraint)
        => await RefusesAsync(
            "segment_sponsor_sighting",
            new(StringComparer.Ordinal)
            {
                ["recording_id"] = $"'{Guid.NewGuid()}'",
                ["starts"] = "interval '600 seconds'",
                ["ends"] = "interval '615 seconds'",
                ["reader_version"] = "1",
                ["shows_sponsors"] = "true",
                ["seen_at"] = "now()",
                [column] = value,
            },
            constraint);

    [Theory(DisplayName = "the table of looks refuses rules or a reader without a number, letters seen after the end, and fewer than no places failed")]
    [InlineData("rules_version", "0", "ck_segment_sighting_rules_version")]
    [InlineData("reader_version", "0", "ck_segment_sighting_reader_version")]
    [InlineData("letters_at", "now() + interval '1 second'", "ck_segment_sighting_letters_at")]
    [InlineData("failed_places", "-1", "ck_segment_sighting_failed_places")]
    public async Task TheLooksRefuseWhatDoesNotHold(string column, string value, string constraint)
        => await RefusesAsync(
            "segment_sighting",
            new(StringComparer.Ordinal)
            {
                ["recording_id"] = $"'{Guid.NewGuid()}'",
                ["rules_version"] = "1",
                ["reader_version"] = "1",
                ["letters_at"] = "NULL",
                ["finished_at"] = "now()",
                ["detected_at"] = "now()",
                ["failed_places"] = "0",
                [column] = value,
            },
            constraint);

    private async Task RefusesAsync(string table, Dictionary<string, string> row, string constraint)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlCommand command = new($"INSERT INTO {table} ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Values)})", connection);

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (refused.SqlState, refused.ConstraintName));
    }

    private async Task<string?> ScalarAsync(string query)
    {
        await using NpgsqlConnection connection = await database.OpenAsync();
        await using NpgsqlCommand command = new(query, connection);

        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}

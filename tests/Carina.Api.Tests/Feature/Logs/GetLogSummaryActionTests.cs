using System.Net;
using System.Text.Json;

using Carina.Domain.Logs;

namespace Carina.Api.Tests.Feature.Logs;

[Trait("Category", "Feature")]
public sealed class GetLogSummaryActionTests
{
    [Fact(DisplayName = "FR-006: the last 24 hours of errors and warnings are counted, with whether the driver's lines are read")]
    public async Task TheLastDayIsCountedWithWhetherTheDriversLinesAreRead()
    {
        await using LogsFeature feature = new();
        feature.Lines.Hold(
            Line(1, LogLevel.Error, LogsFeature.Noon.AddDays(-2)),
            Line(2, LogLevel.Error, LogsFeature.Noon.AddHours(-3)),
            Line(3, LogLevel.Critical, LogsFeature.Noon.AddHours(-2)),
            Line(4, LogLevel.Warning, LogsFeature.Noon.AddHours(-1)),
            Line(5, LogLevel.Information, LogsFeature.Noon));
        feature.Readability.Record(DriverLogReading.Read(0));

        (HttpStatusCode status, JsonElement body) = await feature.GetAsync("/api/logs/summary");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("""{"errors24h":2,"warnings24h":1,"driverReadable":true}""", body.GetProperty("data").GetRawText());
    }

    [Fact(DisplayName = "FR-006: driver lines that cannot be read are said to be unreadable")]
    public async Task DriverLinesThatCannotBeReadAreSaidToBeUnreadable()
    {
        await using LogsFeature feature = new();
        feature.Readability.Record(DriverLogReading.Unreadable);

        (_, JsonElement body) = await feature.GetAsync("/api/logs/summary");

        Assert.False(body.GetProperty("data").GetProperty("driverReadable").GetBoolean());
    }

    private static LogLine Line(long id, LogLevel level, DateTime at)
        => LogLine.Rehydrate(id, at, LogSource.Api, level, "Carina.Made.Up", "A made-up line.", null, null);
}

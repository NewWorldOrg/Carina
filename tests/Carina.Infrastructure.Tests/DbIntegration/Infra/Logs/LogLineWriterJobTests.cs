using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

using LineLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogLineWriterJobTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeardOf<LogLineWriterJob> heard = new();

    private ServiceProvider container = null!;

    public Task InitializeAsync()
    {
        container = database.Infrastructure(replace => replace.AddSingleton<ILogger<LogLineWriterJob>>(heard));

        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "FR-001: a line PostgreSQL refuses for the U+0000 it holds is let go, and the lines on both sides of it are kept")]
    public async Task ALinePostgresRefusesIsLetGoAndTheLinesBesideItAreKept()
    {
        await ClearAsync();
        LogLineBuffer buffer = container.GetRequiredService<LogLineBuffer>();
        buffer.Hold(Said("the line before"));
        buffer.Hold(LogLine.Rehydrate(0, Noon, LogSource.Api, LineLevel.Error, "Made.Up.Category", "a line holding \0", null, null));
        buffer.Hold(Said("the line after"));

        LogLineWriterJob job = container.GetServices<IHostedService>().OfType<LogLineWriterJob>().Single();
        await job.StartAsync(Cancel);
        await job.StopAsync(Cancel);

        Assert.Equal(
            ["the line before", "the line after", $"1 {LogLineWriterJob.RefusedLines}"],
            await MessagesAsync());

        HeardLine said = Assert.Single(heard.Lines);
        Assert.Equal((Microsoft.Extensions.Logging.LogLevel.Warning, "1"), (said.Level, said.Only("Dropped")));
        Assert.Equal(
            PostgresErrorCodes.CharacterNotInRepertoire,
            Assert.IsType<PostgresException>(said.Thrown!.InnerException).SqlState);
    }

    [Fact(DisplayName = "FR-001: a line written through the way every line is written is kept even when what was said held U+0000")]
    public async Task ALineWrittenTheUsualWayIsKeptEvenWhenWhatWasSaidHeldNul()
    {
        await ClearAsync();
        LogLineBuffer buffer = container.GetRequiredService<LogLineBuffer>();
        buffer.Hold(LogLine.Write(
            Noon,
            LogSource.Driver,
            LineLevel.Error,
            "Made.Up\0Category",
            "a line holding \0",
            "a failure holding \0",
            [new LogSubject(LogSubjectKind.Recording, "0123\04567")]));

        LogLineWriterJob job = container.GetServices<IHostedService>().OfType<LogLineWriterJob>().Single();
        await job.StartAsync(Cancel);
        await job.StopAsync(Cancel);

        Assert.Equal(["a line holding �"], await MessagesAsync());
        Assert.Empty(heard.Lines);
    }

    private static LogLine Said(string message)
        => LogLine.Write(Noon, LogSource.Api, LineLevel.Information, "Made.Up.Category", message, null, []);

    private async Task<IReadOnlyList<string>> MessagesAsync()
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<CarinaDbContext>()
            .Set<LogLine>()
            .AsNoTracking()
            .OrderBy(line => line.Id)
            .Select(line => line.Message)
            .ToListAsync(Cancel);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        await clearing.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<LogLine>().ExecuteDeleteAsync(Cancel);
    }
}

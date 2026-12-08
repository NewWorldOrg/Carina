using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Logs;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.Infrastructure.Persistence;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Logs;

[Trait("Category", "DbIntegration")]
public sealed class LogRecordingReaderTests(MigratedRepositoryDatabase database)
    : IClassFixture<MigratedRepositoryDatabase>, IAsyncLifetime
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    private int events = 7100;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "S-1: a recording is read as its programme and the moments it began and stopped, and one still being written has not stopped")]
    public async Task ARecordingIsReadAsItsProgrammeAndItsMoments()
    {
        Recording stopped = await RecordedAsync("Stopped Show", Noon, Noon.AddMinutes(30));
        Recording writing = await RecordedAsync("Writing Show", Noon.AddHours(1), null);

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        ILogRecordingReader reader = Reader(reading);

        Assert.Equal(new LogRecordingTimes("Stopped Show", Noon, Noon.AddMinutes(30)), await reader.FindAsync(stopped.Id, Cancel));
        Assert.Equal(new LogRecordingTimes("Writing Show", Noon.AddHours(1), null), await reader.FindAsync(writing.Id, Cancel));
        Assert.Null(await reader.FindAsync(RecordingId.New(), Cancel));
    }

    [Fact(DisplayName = "S-4: the programmes recorded within a period are those whose recording overlaps it, each named once")]
    public async Task TheProgrammesRecordedWithinAPeriodAreThoseThatOverlapIt()
    {
        DateTime day = Noon.AddDays(10);
        await RecordedAsync("Before", day.AddHours(-2), day.AddHours(-1));
        await RecordedAsync("Across the start", day.AddHours(-1), day);
        await RecordedAsync("Inside", day.AddMinutes(10), day.AddMinutes(20));
        await RecordedAsync("Inside", day.AddMinutes(30), day.AddMinutes(40));
        await RecordedAsync("Still writing", day.AddMinutes(50), null);
        await RecordedAsync("After", day.AddHours(2), day.AddHours(3));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        ILogRecordingReader reader = Reader(reading);
        IReadOnlyList<string> within = await reader.NamesBetweenAsync(day, day.AddHours(1), Cancel);
        IReadOnlyList<string> since = await reader.NamesBetweenAsync(day.AddMinutes(45), null, Cancel);
        IReadOnlyList<string> until = await reader.NamesBetweenAsync(null, day.AddMinutes(-30), Cancel);

        Assert.Equal(
            (true, true, true, false, false, 1),
            (within.Contains("Across the start"), within.Contains("Inside"), within.Contains("Still writing"), within.Contains("Before"), within.Contains("After"), within.Count(name => name == "Inside")));
        Assert.Equal((true, true, false), (since.Contains("After"), since.Contains("Still writing"), since.Contains("Inside")));
        Assert.Equal((true, true, false, false), (until.Contains("Before"), until.Contains("Across the start"), until.Contains("Inside"), until.Contains("Still writing")));
    }

    private static ILogRecordingReader Reader(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ILogRecordingReader>();

    private async Task<Recording> RecordedAsync(string name, DateTime began, DateTime? stopped)
    {
        RecordingId id = RecordingId.New();
        Recording recording = Recording.Begin(
            id,
            null,
            new ProgrammeRef(new NetworkId(32736), new ServiceId(1024), new EventId(++events), began),
            new OutputRoot("primary"),
            RecordingFileName.For(id, ".m2ts"),
            began,
            began.AddMinutes(30),
            new ProgrammeSnapshot(name, string.Empty, string.Empty, [], began, AudioMode.Undetermined, ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone,
            began,
            null,
            true);

        if (stopped is { } at)
        {
            recording.Abort(at);
            recording.Settle(RecordingOutcome.Complete, 188, at);
        }

        await using AsyncServiceScope writing = container.CreateAsyncScope();
        CarinaDbContext context = writing.ServiceProvider.GetRequiredService<CarinaDbContext>();
        context.Add(recording);
        await context.SaveChangesAsync(Cancel);

        return recording;
    }
}

using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

using Heard = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class LogRetentionJobTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly HandTurnedClock clock = new(Noon);

    private readonly HeldLogSettings settings = new();

    private readonly HeldLogLines lines = new();

    private readonly HeardOf<LogRetentionJob> heard = new();

    [Fact(DisplayName = "FR-007: the lines past the days kept are forgotten when the application starts and every hour after")]
    public async Task TheLinesPastTheDaysKeptAreForgottenEveryHour()
    {
        settings.Hold(7);
        LogLine kept = Line(Noon.UtcDateTime.AddDays(-7).AddMinutes(30));
        lines.Hold(Line(Noon.UtcDateTime.AddDays(-8)), kept);

        using LogRetentionJob job = Job();
        await job.StartAsync(Cancel);
        await WaitingAgain("the job never settled into its first wait");

        Assert.Equal([kept], lines.Held);
        Assert.Equal([Hour], clock.Waiting);

        clock.Turn(Hour);
        await Eventually.Happens(() => lines.Forgettings.Count is 2, "the job never forgot again after an hour");
        await WaitingAgain("the job never settled into its second wait");
        await job.StopAsync(Cancel);

        Assert.Empty(lines.Held);
        Assert.Equal([Noon.UtcDateTime.AddDays(-7), Noon.UtcDateTime.AddDays(-7).Add(Hour)], lines.Forgettings);
    }

    [Fact(DisplayName = "FR-007: kept without an end the job forgets nothing")]
    public async Task KeptWithoutAnEndTheJobForgetsNothing()
    {
        settings.Hold(null);
        lines.Hold(Line(Noon.UtcDateTime.AddYears(-3)));

        using LogRetentionJob job = Job();
        await job.StartAsync(Cancel);
        await WaitingAgain("the job never settled into its first wait");
        await job.StopAsync(Cancel);

        Assert.Single(lines.Held);
        Assert.Empty(lines.Forgettings);
    }

    [Fact(DisplayName = "FR-007: a round that fails is logged as an error and the next round still runs")]
    public async Task ARoundThatFailsDoesNotStopTheNext()
    {
        settings.Hold(7);
        lines.Hold(Line(Noon.UtcDateTime.AddDays(-30)));
        FailingOnce failing = new(lines);

        using LogRetentionJob job = Job(failing);
        await job.StartAsync(Cancel);
        await WaitingAgain("the job never settled into its first wait");
        clock.Turn(Hour);
        await Eventually.Happens(() => lines.Held.Count is 0, "the job never forgot after the failure");
        await job.StopAsync(Cancel);

        HeardLine failed = Assert.Single(heard.Lines, line => line.Level is Heard.Error);
        HeardLine again = Assert.Single(heard.Lines, line => line.Text.Contains("passed again", StringComparison.Ordinal));

        Assert.Equal(
            "Forgetting the log lines older than the days they are kept failed; the next one tries again, and a failure "
            + "of the same kind is not written down again until one passes.",
            failed.Text);
        Assert.IsType<InvalidOperationException>(failed.Thrown);
        Assert.Equal(
            (Heard.Information, "Forgetting the log lines older than the days they are kept passed again after 1 failed one(s) over 3600 second(s)."),
            (again.Level, again.Text));
    }

    private LogRetentionJob Job() => Job(lines);

    private LogRetentionJob Job(ILogLineRepository repository)
    {
        ServiceCollection services = new();
        services.AddScoped<ILogSettingsRepository>(_ => settings);
        services.AddScoped(_ => repository);
        services.AddSingleton<TimeProvider>(clock);
        services.AddScoped<LogRetentionDomainService>();

        return new LogRetentionJob(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), clock, heard);
    }

    private Task WaitingAgain(string what) => Eventually.Happens(() => clock.Pending is 1, what);

    private static LogLine Line(DateTime at)
        => LogLine.Write(at, LogSource.Api, LogLevel.Information, "Carina.Made.Up.Category", "A made-up line.", null, []);

    private sealed class FailingOnce(HeldLogLines held) : ILogLineRepository
    {
        private int failures;

        public Task AddAsync(IReadOnlyList<LogLine> lines, CancellationToken cancellationToken)
            => held.AddAsync(lines, cancellationToken);

        public Task<int> ForgetWrittenBeforeAsync(DateTime before, CancellationToken cancellationToken)
            => Interlocked.Increment(ref failures) is 1
                ? throw new InvalidOperationException("The made-up store fell over.")
                : held.ForgetWrittenBeforeAsync(before, cancellationToken);

        public Task<IReadOnlyList<LogLine>> ListAsync(
            LogLineSelection selection,
            long? before,
            long? after,
            int take,
            CancellationToken cancellationToken)
            => held.ListAsync(selection, before, after, take, cancellationToken);

        public IAsyncEnumerable<LogLine> ReadOldestFirstAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.ReadOldestFirstAsync(selection, cancellationToken);

        public Task<LogLineMeasure> MeasureAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.MeasureAsync(selection, cancellationToken);

        public Task<IReadOnlyList<LogSubject>> SubjectsAsync(LogLineSelection selection, CancellationToken cancellationToken)
            => held.SubjectsAsync(selection, cancellationToken);

        public Task<LogLineTally> TallySinceAsync(DateTime since, CancellationToken cancellationToken)
            => held.TallySinceAsync(since, cancellationToken);
    }
}

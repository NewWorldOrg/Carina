using Carina.Domain.Base;
using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class DriverLogReadingJobTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly HandTurnedClock clock = new(Noon);

    private readonly HeldDriverObservation status = new()
    {
        Current = DriverObservation.Of(new DriverHello(DriverProtocol.Version, "boot-a", [DriverCapabilities.Logs]), []),
    };

    private readonly ScriptedDriverClient driver = new();

    private readonly HeldLogSettings settings = new();

    private readonly HeldLogLines lines = new();

    private readonly DriverLogReadability readability = new();

    private readonly HeardOf<DriverLogReadingJob> heard = new();

    [Fact(DisplayName = "FR-002: the driver's lines are read when the application starts and every five seconds after")]
    public async Task TheDriversLinesAreReadEveryFiveSeconds()
    {
        driver.LogsAnswer = (after, _) => Answer(after + 1);

        using DriverLogReadingJob job = Job(lines);
        await job.StartAsync(Cancel);
        await WaitingAgain("the job never settled into its first wait");

        Assert.Equal(["line 1"], lines.Held.Select(line => line.Message));
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waiting);

        clock.Turn(DriverLogReadingJob.BetweenRounds);
        await Eventually.Happens(() => lines.Held.Count is 2, "the job never read again after five seconds");
        await WaitingAgain("the job never settled into its second wait");
        await job.StopAsync(Cancel);

        Assert.Equal(["line 1", "line 2"], lines.Held.Select(line => line.Message));
        Assert.True(readability.Readable);
    }

    [Fact(DisplayName = "FR-006: the driver's lines are said to be unreadable until a round has read them")]
    public async Task TheLinesAreUnreadableUntilARoundHasReadThem()
    {
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        using DriverLogReadingJob job = Job(lines);
        bool beforeTheFirstRound = readability.Readable;

        await job.ReadOnceAsync(Cancel);

        Assert.Equal((false, true), (beforeTheFirstRound, readability.Readable));
    }

    [Fact(DisplayName = "FR-006: a round that cannot reach the driver says its lines cannot be read, and one that reads them again says they can")]
    public async Task ARoundThatCannotReachTheDriverSaysItsLinesCannotBeRead()
    {
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        using DriverLogReadingJob job = Job(lines);

        await job.ReadOnceAsync(Cancel);
        bool whileAnswering = readability.Readable;
        driver.LogsAnswer = (_, _) => DriverCall<DriverLogsDto>.Unreachable("The made-up driver went away.");
        await job.ReadOnceAsync(Cancel);
        bool whileAway = readability.Readable;
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        await job.ReadOnceAsync(Cancel);

        Assert.Equal((true, false, true), (whileAnswering, whileAway, readability.Readable));
    }

    [Fact(DisplayName = "FR-006: a driver that does not offer its lines leaves them unreadable")]
    public async Task ADriverThatDoesNotOfferItsLinesLeavesThemUnreadable()
    {
        status.Current = DriverObservation.Of(new DriverHello(DriverProtocol.Version, "boot-a", [DriverCapabilities.Recording]), []);
        using DriverLogReadingJob job = Job(lines);

        await job.ReadOnceAsync(Cancel);

        Assert.False(readability.Readable);
        Assert.Empty(driver.LogAsks);
    }

    [Fact(DisplayName = "FR-002: rounds whose lines cannot be kept are warned of once, and the next round reads on")]
    public async Task RoundsWhoseLinesCannotBeKeptAreWarnedOfOnce()
    {
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        using DriverLogReadingJob job = Job(lines);
        lines.Refusing = true;

        await job.ReadOnceAsync(Cancel);
        await job.ReadOnceAsync(Cancel);
        lines.Refusing = false;
        await job.ReadOnceAsync(Cancel);

        Assert.Single(heard.Said, said => said.StartsWith("Warning ", StringComparison.Ordinal));
        Assert.Equal(["line 1"], lines.Held.Select(line => line.Message));
        Assert.Equal([0L, 0L, 0L], driver.LogAsks.Select(ask => ask.After));
    }

    [Fact(DisplayName = "FR-002: the round that keeps the driver's lines again after rounds that could not says so once")]
    public async Task TheRoundThatKeepsTheLinesAgainSaysSoOnce()
    {
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        using DriverLogReadingJob job = Job(lines);

        await job.ReadOnceAsync(Cancel);
        lines.Refusing = true;
        await job.ReadOnceAsync(Cancel);
        await job.ReadOnceAsync(Cancel);
        lines.Refusing = false;
        await job.ReadOnceAsync(Cancel);
        await job.ReadOnceAsync(Cancel);

        Assert.Equal(
            [Microsoft.Extensions.Logging.LogLevel.Warning, Microsoft.Extensions.Logging.LogLevel.Information],
            heard.Lines.Select(line => line.Level));
        Assert.IsType<InvalidOperationException>(heard.Lines[0].Thrown);
        Assert.Equal(
            ("The driver's log lines are kept again.", (Exception?)null),
            (heard.Lines[1].Text, heard.Lines[1].Thrown));
    }

    [Fact(DisplayName = "FR-002: rounds that keep the driver's lines one after another say nothing")]
    public async Task RoundsThatKeepTheLinesOneAfterAnotherSayNothing()
    {
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        using DriverLogReadingJob job = Job(lines);

        await job.ReadOnceAsync(Cancel);
        await job.ReadOnceAsync(Cancel);

        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "a driver that does not hand over its lines is one warning with what was thrown, kept to debug while it stays away, and one line when it hands them over again")]
    public async Task ADriverThatDoesNotHandOverItsLinesIsOneWarningAndOneLineWhenItDoesAgain()
    {
        IOException thrown = new("the made-up socket was not there");
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        using DriverLogReadingJob job = Job(lines);

        await job.ReadOnceAsync(Cancel);
        driver.LogsAnswer = (_, _) => DriverCall<DriverLogsDto>.Unreachable("The made-up driver went away.", thrown);
        await job.ReadOnceAsync(Cancel);
        await job.ReadOnceAsync(Cancel);
        driver.LogsAnswer = (after, _) => Answer(after + 1);
        await job.ReadOnceAsync(Cancel);
        await job.ReadOnceAsync(Cancel);

        Assert.Equal(
            [
                Microsoft.Extensions.Logging.LogLevel.Warning,
                Microsoft.Extensions.Logging.LogLevel.Debug,
                Microsoft.Extensions.Logging.LogLevel.Information,
            ],
            heard.Lines.Select(line => line.Level));
        Assert.Same(thrown, heard.Lines[0].Thrown);
        Assert.Equal(DriverCallOutcome.Unreachable, heard.Lines[0].Value("Outcome"));
        Assert.Equal("The made-up driver went away.", heard.Lines[0].Only("Reason"));
        Assert.Equal("The driver hands over its log lines again.", heard.Lines[2].Text);
    }

    private DriverLogReadingJob Job(ILogLineRepository repository)
    {
        ServiceCollection services = new();
        services.AddSingleton<IDriverStatusReader>(status);
        services.AddSingleton<IDriverClient>(driver);
        services.AddScoped<ILogSettingsRepository>(_ => settings);
        services.AddScoped(_ => repository);
        services.AddScoped<IAtomicWrite, UnguardedWrites>();
        services.AddScoped<DriverLogDomainService>();

        return new DriverLogReadingJob(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            readability,
            clock,
            heard);
    }

    private Task WaitingAgain(string what) => Eventually.Happens(() => clock.Pending is 1, what);

    private static DriverCall<DriverLogsDto> Answer(long seq)
        => DriverCall<DriverLogsDto>.Reached(new DriverLogsDto
        {
            BootId = "boot-a",
            Lines =
            [
                new DriverLogLineDto
                {
                    Seq = seq,
                    At = Noon.AddSeconds(seq),
                    Level = DriverLogLevel.Information,
                    Category = "Made.Up.Tuning",
                    Message = $"line {seq}",
                },
            ],
        });
}

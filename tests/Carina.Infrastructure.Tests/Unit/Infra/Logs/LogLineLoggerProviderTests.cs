using Carina.Domain.Logs;
using Carina.Infrastructure.Auth;
using Carina.Infrastructure.Logs;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

using LineLevel = Carina.Domain.Logs.LogLevel;
using SaidLevel = Microsoft.Extensions.Logging.LogLevel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineLoggerProviderTests
{
    private const string Category = "Carina.Made.Up.Category";

    private const string Recording = "0123456789abcdef0123456789abcdef";

    private static readonly DateTimeOffset Noon = new(2031, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly LogLineBuffer buffer = new();

    private readonly HandTurnedClock clock = new(Noon);

    [Theory(DisplayName = "FR-001: information, warnings, errors and critical lines are kept at their level, and finer lines are not")]
    [InlineData(SaidLevel.Trace, null)]
    [InlineData(SaidLevel.Debug, null)]
    [InlineData(SaidLevel.Information, LineLevel.Information)]
    [InlineData(SaidLevel.Warning, LineLevel.Warning)]
    [InlineData(SaidLevel.Error, LineLevel.Error)]
    [InlineData(SaidLevel.Critical, LineLevel.Critical)]
    [InlineData(SaidLevel.None, null)]
    public void LinesFromInformationUpAreKeptAtTheirLevel(SaidLevel said, LineLevel? kept)
    {
        ILogger logger = Provider().CreateLogger(Category);

        logger.Log(said, "A made-up line.");

        Assert.Equal(kept is not null, logger.IsEnabled(said));
        Assert.Equal(kept, buffer.Take(1).SingleOrDefault()?.Level);
    }

    [Fact(DisplayName = "FR-001: a line is kept as coming from the API, with when it was written, its category, its text with the values in it and the whole exception")]
    public void ALineIsKeptWithWhatItSaid()
    {
        InvalidOperationException failure = new("A made-up failure.");

        Provider().CreateLogger(Category).LogError(failure, "Recording {Recording} could not be made up.", Recording);

        LogLine line = Assert.Single(buffer.Take(10));
        Assert.Equal(
            (Noon.UtcDateTime, LogSource.Api, Category, $"Recording {Recording} could not be made up.", failure.ToString()),
            (line.WrittenAt, line.Source, line.Category, line.Message, line.Exception));
        Assert.Equal([new LogSubject(LogSubjectKind.Recording, Recording)], line.Subjects!);
    }

    [Fact(DisplayName = "FR-001: a line keeps the time the clock says when it is written")]
    public void ALineKeepsTheTimeItIsWritten()
    {
        ILogger logger = Provider().CreateLogger(Category);
        clock.Turn(TimeSpan.FromSeconds(3));

        logger.LogInformation("A made-up line.");

        Assert.Equal(Noon.UtcDateTime.AddSeconds(3), Assert.Single(buffer.Take(10)).WrittenAt);
    }

    [Fact(DisplayName = "FR-001: the lines of the job that writes the lines are not kept")]
    public void TheLinesOfTheJobThatWritesTheLinesAreNotKept()
    {
        ILogger logger = Provider().CreateLogger(typeof(LogLineWriterJob).FullName!);

        logger.LogWarning("A made-up line of the writer.");

        Assert.False(logger.IsEnabled(SaidLevel.Critical));
        Assert.Equal(0, buffer.Count);
    }

    [Fact(DisplayName = "NFR: the line that hands over the first password is not kept")]
    public void TheLineThatHandsOverTheFirstPasswordIsNotKept()
    {
        ILogger logger = Provider().CreateLogger(typeof(LocalAccountBootstrap).FullName!);

        logger.LogWarning(LocalAccountBootstrap.TheFirstPassword, "A made-up line with a first password.");

        Assert.Equal(0, buffer.Count);
    }

    [Fact(DisplayName = "the other lines of the start that makes the first account are kept, so an account that could not be made can be read where the lines are read")]
    public void TheOtherLinesOfTheStartThatMakesTheFirstAccountAreKept()
    {
        ILogger logger = Provider().CreateLogger(typeof(LocalAccountBootstrap).FullName!);
        InvalidOperationException failure = new("A made-up failure.");

        logger.LogError(failure, "A made-up line saying the account could not be made.");

        LogLine line = Assert.Single(buffer.Take(10));
        Assert.Equal(
            (LineLevel.Error, typeof(LocalAccountBootstrap).FullName, failure.ToString()),
            (line.Level, line.Category, line.Exception));
    }

    [Fact(DisplayName = "NFR: a line of another category is kept even when it carries the number the first password is said under")]
    public void ALineOfAnotherCategoryUnderTheSameNumberIsKept()
    {
        Provider().CreateLogger(Category).LogWarning(LocalAccountBootstrap.TheFirstPassword, "A made-up line.");

        Assert.Equal(1, buffer.Count);
    }

    private LogLineLoggerProvider Provider() => new(buffer, clock);
}

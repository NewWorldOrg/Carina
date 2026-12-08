using System.Reflection;

using Carina.Infrastructure.Hosting;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Hosting;

[Trait("Category", "Unit")]
public sealed class JobRoundsTests
{
    private const string Round = "A made-up pass";

    private static readonly string[] JobsThatEndTheirRoundsThemselves =
    [
        "ClientSecretSealing",
        "DriverConnectionSupervisor",
        "DriverLogReadingJob",
        "LocalAccountBootstrap",
        "LogLineWriterJob",
        "LowestPriorityCheck",
    ];

    private readonly HeardOf<JobRoundsTests> heard = new();

    private readonly HandTurnedClock clock = new();

    [Fact(DisplayName = "the first round that fails is one error with the exception, and it says the next one tries again rather than that the next one is unaffected")]
    public async Task TheFirstRoundThatFailsIsOneErrorWithTheException()
    {
        JobRounds rounds = Rounds();
        InvalidOperationException failure = new("the store is away");

        RoundEnd end = await rounds.RunAsync(() => throw failure, CancellationToken.None);

        HeardLine line = Assert.Single(heard.Lines);
        Assert.Equal(RoundEnd.Failed, end);
        Assert.Equal(
            (LogLevel.Error, "A made-up pass failed; the next one tries again, and a failure of the same kind is not written down again until one passes.", failure),
            (line.Level, line.Text, line.Thrown));
        Assert.Equal(Round, line.Only("Round"));
        Assert.DoesNotContain("unaffected", line.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "rounds that go on failing the same way are told at debug, with the exception and how many have failed in a row, so that a store that is away for an hour is one error")]
    public async Task RoundsThatGoOnFailingTheSameWayAreToldAtDebug()
    {
        JobRounds rounds = Rounds();

        for (int round = 0; round < 30; round++)
        {
            await rounds.RunAsync(() => throw new InvalidOperationException($"try {round}"), CancellationToken.None);
        }

        Assert.Single(heard.Lines, line => line.Level is LogLevel.Error);
        Assert.Equal(29, heard.Lines.Count(line => line.Level is LogLevel.Debug));
        HeardLine last = heard.Lines[^1];
        Assert.Equal("A made-up pass failed the same way again, 30 in a row now; the next one tries again.", last.Text);
        Assert.IsType<InvalidOperationException>(last.Thrown);
    }

    [Fact(DisplayName = "a failure of another kind in the middle of a run of failures is an error of its own, and going back to a kind already told is not")]
    public async Task AFailureOfAnotherKindIsAnErrorOfItsOwn()
    {
        JobRounds rounds = Rounds();

        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        await rounds.RunAsync(() => throw new InvalidOperationException("made up", new IOException("made up")), CancellationToken.None);
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);

        Assert.Equal(
            [LogLevel.Error, LogLevel.Error, LogLevel.Debug],
            heard.Lines.Select(line => line.Level));
        Assert.IsType<IOException>(heard.Lines[1].Thrown!.InnerException);
    }

    [Fact(DisplayName = "the round that passes after failures is one line of information that says how many failed and over how many seconds, and rounds that pass after it say nothing")]
    public async Task TheRoundThatPassesAfterFailuresSaysHowManyFailedAndForHowLong()
    {
        JobRounds rounds = Rounds();

        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        clock.Turn(TimeSpan.FromSeconds(40));
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        clock.Turn(TimeSpan.FromSeconds(80));
        RoundEnd end = await rounds.RunAsync(() => Task.CompletedTask, CancellationToken.None);
        await rounds.RunAsync(() => Task.CompletedTask, CancellationToken.None);

        HeardLine again = Assert.Single(heard.Lines, line => line.Level is LogLevel.Information);
        Assert.Equal(RoundEnd.Passed, end);
        Assert.Equal("A made-up pass passed again after 2 failed one(s) over 120 second(s).", again.Text);
        Assert.Equal((Round, 2), (again.Only("Round"), again.Value("Failed")));
        Assert.Null(again.Thrown);
        Assert.Same(again, heard.Lines[^1]);
    }

    [Fact(DisplayName = "a failure after a round passed is an error again, even of a kind told before that round")]
    public async Task AFailureAfterARoundPassedIsAnErrorAgain()
    {
        JobRounds rounds = Rounds();

        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        await rounds.RunAsync(() => Task.CompletedTask, CancellationToken.None);
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);

        Assert.Equal(
            [LogLevel.Error, LogLevel.Information, LogLevel.Error],
            heard.Lines.Select(line => line.Level));
    }

    [Fact(DisplayName = "rounds that pass with no failure before them say nothing")]
    public async Task RoundsThatPassSayNothing()
    {
        JobRounds rounds = Rounds();

        await rounds.RunAsync(() => Task.CompletedTask, CancellationToken.None);
        await rounds.RunAsync(() => Task.CompletedTask, CancellationToken.None);

        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "a round called off because the job is stopping says so to its caller and leaves no line, and does not count as a failure or a pass")]
    public async Task ARoundCalledOffBecauseTheJobIsStoppingLeavesNoLine()
    {
        JobRounds rounds = Rounds();
        using CancellationTokenSource stopping = new();

        await stopping.CancelAsync();
        RoundEnd end = await rounds.RunAsync(() => Task.FromCanceled(stopping.Token), stopping.Token);

        Assert.Equal(RoundEnd.Stopped, end);
        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "a round that was cancelled while the job was not stopping is a failure like any other")]
    public async Task ARoundCancelledWhileTheJobWasNotStoppingIsAFailure()
    {
        JobRounds rounds = Rounds();

        RoundEnd end = await rounds.RunAsync(() => throw new OperationCanceledException("a wait inside ran out"), CancellationToken.None);

        Assert.Equal(RoundEnd.Failed, end);
        Assert.Equal(LogLevel.Error, Assert.Single(heard.Lines).Level);
    }

    [Fact(DisplayName = "more kinds of failure than are remembered start the memory over, so that it never holds more than that and a new kind is always an error")]
    public async Task MoreKindsThanAreRememberedStartTheMemoryOver()
    {
        JobRounds rounds = Rounds();
        Exception[] kinds =
        [
            new InvalidOperationException("made up"),
            new IOException("made up"),
            new TimeoutException("made up"),
            new FormatException("made up"),
            new NotSupportedException("made up"),
            new ArgumentException("made up"),
            new InvalidCastException("made up"),
            new ArithmeticException("made up"),
            new KeyNotFoundException("made up"),
        ];

        Assert.Equal(JobRounds.MostKindsRemembered + 1, kinds.Length);

        foreach (Exception kind in kinds)
        {
            await rounds.RunAsync(() => throw kind, CancellationToken.None);
        }

        await rounds.RunAsync(() => throw kinds[^1], CancellationToken.None);
        await rounds.RunAsync(() => throw kinds[0], CancellationToken.None);

        Assert.Equal(
            [.. Enumerable.Repeat(LogLevel.Error, kinds.Length), LogLevel.Debug, LogLevel.Error],
            heard.Lines.Select(line => line.Level));
    }

    [Fact(DisplayName = "rounds that fail side by side are counted one by one and told as one error")]
    public async Task RoundsThatFailSideBySideAreCountedOneByOne()
    {
        JobRounds rounds = Rounds();

        await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(
            () => rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None))));
        await rounds.RunAsync(() => Task.CompletedTask, CancellationToken.None);

        Assert.Single(heard.Lines, line => line.Level is LogLevel.Error);
        Assert.Equal(63, heard.Lines.Count(line => line.Level is LogLevel.Debug));
        Assert.Equal(64, Assert.Single(heard.Lines, line => line.Level is LogLevel.Information).Value("Failed"));
    }

    [Fact(DisplayName = "what is remembered is changed before the line is written, so a logger that fails does not leave the same error to be written again")]
    public async Task WhatIsRememberedIsChangedBeforeTheLineIsWritten()
    {
        JobRounds rounds = Rounds();
        int said = 0;
        heard.WhenSaying = _ =>
        {
            if (Interlocked.Increment(ref said) is 1)
            {
                throw new InvalidOperationException("the logger fell over");
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => rounds.RunAsync(() => throw new IOException("made up"), CancellationToken.None));
        await rounds.RunAsync(() => throw new IOException("made up"), CancellationToken.None);

        Assert.Equal([LogLevel.Error, LogLevel.Debug], heard.Lines.Select(line => line.Level));
    }

    [Fact(DisplayName = "a stage that catches its own failure to note it hands the failure here and is told the same way as a round, with what it leaves meanwhile")]
    public void AStageThatCatchesItsOwnFailureIsToldTheSameWay()
    {
        JobRounds stage = new(heard, clock, Round, "what was there stays as it was");
        InvalidOperationException failure = new("the store is away");

        stage.Failed(failure);
        stage.Failed(new InvalidOperationException("the store is still away"));
        stage.Passed();

        Assert.Equal(
            [LogLevel.Error, LogLevel.Debug, LogLevel.Information],
            heard.Lines.Select(line => line.Level));
        Assert.Equal(
            "A made-up pass failed, so what was there stays as it was; the next one tries again, and a failure of the "
            + "same kind is not written down again until one passes.",
            heard.Lines[0].Text);
        Assert.Same(failure, heard.Lines[0].Thrown);
    }

    [Fact(DisplayName = "a failure that goes on is an error again once a day, with how many have failed in a row and for how long, so that it is still in the log after the first error is gone")]
    public async Task AFailureThatGoesOnIsAnErrorAgainOnceADay()
    {
        JobRounds rounds = Rounds();

        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        clock.Turn(TimeSpan.FromHours(12));
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        clock.Turn(TimeSpan.FromHours(12));
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        clock.Turn(TimeSpan.FromHours(1));
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);
        clock.Turn(TimeSpan.FromHours(23));
        await rounds.RunAsync(() => throw new InvalidOperationException("made up"), CancellationToken.None);

        Assert.Equal(
            [LogLevel.Error, LogLevel.Debug, LogLevel.Error, LogLevel.Debug, LogLevel.Error],
            heard.Lines.Select(line => line.Level));
        HeardLine again = heard.Lines[2];
        Assert.Equal(
            "A made-up pass has failed the same way for 86400 second(s), 3 in a row now; the next one tries again.",
            again.Text);
        Assert.Equal((3, 86400.0), (again.Value("Failed"), again.Value("Seconds")));
        Assert.IsType<InvalidOperationException>(again.Thrown);
        Assert.Equal(5, heard.Lines[^1].Value("Failed"));
    }

    [Fact(DisplayName = "a stage hands in the values its line names, and they are on the first error and on the one told again a day later")]
    public void AStageHandsInTheValuesItsLineNames()
    {
        JobRounds stage = new(heard, clock, Round, "it starts again from {Revision}");

        stage.Failed(new InvalidOperationException("made up"), 41L);
        clock.Turn(TimeSpan.FromDays(1));
        stage.Failed(new InvalidOperationException("made up"), 42L);

        Assert.Equal(
            "A made-up pass failed, so it starts again from 41; the next one tries again, and a failure of the same "
            + "kind is not written down again until one passes.",
            heard.Lines[0].Text);
        Assert.Equal(41L, heard.Lines[0].Value("Revision"));
        Assert.Equal(
            "A made-up pass has failed the same way for 86400 second(s), 2 in a row now, so it starts again from 42; "
            + "the next one tries again.",
            heard.Lines[1].Text);
        Assert.Equal(42L, heard.Lines[1].Value("Revision"));
    }

    [Fact(DisplayName = "values that do not match the holes of the line are refused rather than written into the wrong places")]
    public void ValuesThatDoNotMatchTheHolesAreRefused()
    {
        JobRounds stage = new(heard, clock, Round, "it starts again from {Revision}");

        Assert.Throws<ArgumentException>(() => stage.Failed(new InvalidOperationException("made up")));
        Assert.Throws<ArgumentException>(() => Rounds().Failed(new InvalidOperationException("made up"), 1));
        Assert.Empty(heard.Lines);
    }

    [Fact(DisplayName = "every background job of the infrastructure ends its rounds through this, except the ones listed here, which tell their own trouble when it changes or run no rounds")]
    public void EveryBackgroundJobEndsItsRoundsThroughThis()
    {
        string[] without =
        [
            .. typeof(JobRounds).Assembly.GetTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(BackgroundService).IsAssignableFrom(type))
                .Where(type => !type
                    .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                    .Any(field => field.FieldType == typeof(JobRounds)))
                .Select(type => type.Name)
                .Order(StringComparer.Ordinal),
        ];

        Assert.Equal(JobsThatEndTheirRoundsThemselves, without);
    }

    private JobRounds Rounds() => new(heard, clock, Round);
}

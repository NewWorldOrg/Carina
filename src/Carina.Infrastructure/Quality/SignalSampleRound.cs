using System.Globalization;

using Carina.Domain.Driver;
using Carina.Domain.Quality;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Quality;

public sealed record SignalSampleTaking(int Taken, int NotTaken, int Unnamed, int Measured, int Closed);

public sealed class SignalSampleRound(
    IDriverClient driver,
    QualitySessionMeasuringDomainService measuring,
    IQualitySignalSampleRepository samples,
    TimeProvider clock,
    TroublesAlreadyTold told,
    ILogger<SignalSampleRound> logger)
{
    private const string SessionsNothingNames = "sessions-no-candidate-names";

    private const string DriverDidNotSay = "signal-sample-driver-did-not-say";

    private const string AnsweredWithoutSayingWhy = "it answered without saying why";

    private static readonly SignalSampleTaking NothingTaken = new(0, 0, 0, 0, 0);

    public async Task<SignalSampleTaking> TakeAsync(CancellationToken cancellationToken)
    {
        DriverCall<DriverHello> greeting = await driver.GetHealthAsync(cancellationToken);

        if (!greeting.TryGetValue(out DriverHello? hello) || string.IsNullOrEmpty(hello.InstanceId))
        {
            TellItWasNotSaid(greeting, "which instance it is", "no signal sample is taken", "it named no instance");

            return NothingTaken;
        }

        DriverCall<IReadOnlyList<TunerSnapshot>> asked = await driver.GetTunersAsync(cancellationToken);

        if (!asked.TryGetValue(out IReadOnlyList<TunerSnapshot>? tuners))
        {
            TellItWasNotSaid(asked, "what tuners it holds", "no signal sample is taken", AnsweredWithoutSayingWhy);

            return NothingTaken;
        }

        DateTime at = clock.GetUtcNow().UtcDateTime;
        SignalSampleSources sources = await measuring.LocateAsync(tuners, cancellationToken);
        List<QualitySignalSample> taking =
        [
            .. sources.Sources.Select(source => SignalSampleIntake.Take(source.AskOf(hello.InstanceId), at)),
        ];

        await samples.AddAsync(taking, cancellationToken);

        Tell(sources.Unnamed);

        QualitySessionTally tally = await MeasureSessionsAsync(hello, sources, at, cancellationToken);

        return new SignalSampleTaking(
            taking.Count(sample => sample.Signal.WasTaken),
            taking.Count(sample => !sample.Signal.WasTaken),
            sources.Unnamed,
            tally.Measured,
            tally.Closed);
    }

    private void Tell(int unnamed)
    {
        if (unnamed > 0)
        {
            logger.Log(
                told.IsNews(SessionsNothingNames, Guid.Empty, unnamed.ToString(CultureInfo.InvariantCulture))
                    ? LogLevel.Warning
                    : LogLevel.Debug,
                "{Unnamed} session(s) are held on a multiplex no candidate channel names, so what they measure "
                + "has no channel to be filed under; this is said again when that number changes.",
                unnamed);

            return;
        }

        if (told.Cleared(SessionsNothingNames, Guid.Empty))
        {
            logger.LogInformation(
                "Every session the driver holds is on a multiplex a candidate channel names again.");
        }
    }

    private async Task<QualitySessionTally> MeasureSessionsAsync(
        DriverHello hello,
        SignalSampleSources sources,
        DateTime at,
        CancellationToken cancellationToken)
    {
        DriverCall<IReadOnlyList<SessionSnapshot>> listed = await driver.GetActiveSessionsAsync(cancellationToken);

        if (!listed.TryGetValue(out IReadOnlyList<SessionSnapshot>? sessions))
        {
            TellItWasNotSaid(
                listed,
                "which sessions it holds",
                "what each session measured is not written down",
                AnsweredWithoutSayingWhy);

            return new QualitySessionTally(0, 0);
        }

        if (told.Cleared(DriverDidNotSay, Guid.Empty))
        {
            logger.LogInformation(
                "The driver says what it holds again, so signal samples are taken and what each session measured is "
                + "written down again.");
        }

        return await measuring.MeasureAsync(hello, sessions, sources, at, cancellationToken);
    }

    private void TellItWasNotSaid<T>(DriverCall<T> asked, string what, string consequence, string otherwise)
    {
        bool news = told.IsNews(DriverDidNotSay, Guid.Empty, $"{what}|{asked.Outcome}");

        logger.Log(
            news ? LogLevel.Warning : LogLevel.Debug,
            asked.Cause,
            "The driver did not say {What} ({Outcome}: {Reason}), so {Consequence} until it answers; this is said "
            + "again when what it did not say changes.",
            what,
            asked.Outcome,
            asked.Failure ?? asked.Problem?.Title ?? otherwise,
            consequence);
    }
}

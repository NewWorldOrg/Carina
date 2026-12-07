using Carina.Domain.Channels;
using Carina.Domain.Driver;
using Carina.Infrastructure.Logs;

using Microsoft.Extensions.Logging;

using Puppis.Contracts;

namespace Carina.Infrastructure.Channels;

public sealed class TunerCapacityDirectory(
    IDriverClient driver,
    TroublesAlreadyTold told,
    ILogger<TunerCapacityDirectory> logger) : ITunerCapacityDirectory
{
    public const string LedgerTrouble = "tuner-capacity-ledger";

    public const string TunersTrouble = "tuner-capacity-tuners";

    public async Task<TunerCapacity?> ReadAsync(CancellationToken cancellationToken)
    {
        DriverCall<TunerLedgerDto> ledger = await driver.GetTunerLedgerAsync(cancellationToken);

        if (!ledger.TryGetValue(out TunerLedgerDto? document))
        {
            logger.Log(
                told.IsNews(LedgerTrouble, Guid.Empty, ledger.Outcome.ToString()) ? LogLevel.Warning : LogLevel.Debug,
                ledger.Cause,
                "The tuner ledger could not be read from the driver ({Outcome}: {Problem}); how many tuners there are is "
                + "not known until it can.",
                ledger.Outcome,
                ledger.Problem?.Title ?? ledger.Failure);

            return null;
        }

        if (told.Cleared(LedgerTrouble, Guid.Empty))
        {
            logger.LogInformation("The tuner ledger can be read from the driver again.");
        }

        DriverCall<IReadOnlyList<TunerSnapshot>> tuners = await driver.GetTunersAsync(cancellationToken);

        if (!tuners.TryGetValue(out IReadOnlyList<TunerSnapshot>? snapshots))
        {
            logger.Log(
                told.IsNews(TunersTrouble, Guid.Empty, tuners.Outcome.ToString()) ? LogLevel.Warning : LogLevel.Debug,
                tuners.Cause,
                "What the tuners are doing could not be read from the driver ({Outcome}: {Problem}); the tuners are counted "
                + "from the ledger alone until it can.",
                tuners.Outcome,
                tuners.Problem?.Title ?? tuners.Failure);

            return TunerCapacity.Of(document.Tuners, []);
        }

        if (told.Cleared(TunersTrouble, Guid.Empty))
        {
            logger.LogInformation("What the tuners are doing can be read from the driver again.");
        }

        return TunerCapacity.Of(document.Tuners, snapshots);
    }
}

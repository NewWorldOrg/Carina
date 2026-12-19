using Carina.Domain.Base;

namespace Carina.Domain.Encodings;

public enum EncodeQualityState
{
    Measured = 1,

    NotMeasured = 2,

    Measuring = 3,

    Waiting = 4,

    Failed = 5,

    NoSample = 6,
}

public sealed record EncodeQualityStanding(EncodeQualityState State, EncodeQualityMeasurement? Settled, EncodeQualityReason? Reason)
{
    public static readonly EncodeQualityStanding NotMeasured = new(EncodeQualityState.NotMeasured, null, null);
}

public static class EncodeQualityStandings
{
    public static readonly TimeSpan TriedAgainAfter = TimeSpan.FromHours(24);

    public static bool IsDue(EncodeQualityCase? measured, IReadOnlyList<EncodeQualityMeasurement> newestFirst, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        DateTime at = UtcTimes.Required(now, nameof(now));

        if (measured is not { IsMeasured: true, IsRead: true })
        {
            return false;
        }

        return newestFirst.FirstOrDefault() switch
        {
            null => true,
            { Outcome: EncodeQualityOutcome.Measured } => false,
            { Outcome: EncodeQualityOutcome.Failed } failed => at - failed.MeasuredAt >= TriedAgainAfter,
            _ => true,
        };
    }

    public static EncodeQualityStanding Of(
        EncodeQualityCase? measured,
        IReadOnlyList<EncodeQualityMeasurement> newestFirst,
        bool measuring,
        bool placed,
        DateTime now)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        if (measured is not { IsMeasured: true })
        {
            return EncodeQualityStanding.NotMeasured;
        }

        EncodeQualityMeasurement? settled = newestFirst.FirstOrDefault(each => each.Outcome is not EncodeQualityOutcome.Asked);

        if (measuring)
        {
            return new EncodeQualityStanding(EncodeQualityState.Measuring, settled, null);
        }

        if (!measured.IsRead)
        {
            return new EncodeQualityStanding(EncodeQualityState.Waiting, settled, EncodeQualityReason.ProgrammeVersionUnread);
        }

        if (IsDue(measured, newestFirst, now) && newestFirst.FirstOrDefault() is not { Outcome: EncodeQualityOutcome.NoSample })
        {
            return new EncodeQualityStanding(EncodeQualityState.Waiting, settled, placed ? null : EncodeQualityReason.OutputRootNotHeld);
        }

        return new EncodeQualityStanding(
            settled?.Outcome switch
            {
                EncodeQualityOutcome.Failed => EncodeQualityState.Failed,
                EncodeQualityOutcome.NoSample => EncodeQualityState.NoSample,
                _ => EncodeQualityState.Measured,
            },
            settled,
            settled?.Reason);
    }

    public static int? Quantiser(IReadOnlyList<EncodeQualityMeasurement> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        return newestFirst.FirstOrDefault(each => each.Outcome is EncodeQualityOutcome.Measured)?.Quantiser;
    }

    public static int InUse(
        IReadOnlyList<EncodeQualityMeasurement> newestFirst,
        EncodeQualityMeasurement? lastOfTheShape,
        ConstantQuantiser? standingForTheShape)
        => Quantiser(newestFirst) ?? lastOfTheShape?.Quantiser ?? standingForTheShape?.Quantiser ?? EncodeProfileDefaults.Quantiser;
}

namespace Carina.Domain.Recordings;

public sealed record RecordingVerdict
{
    private RecordingVerdict(
        RecordingOutcome outcome,
        double coverage,
        IReadOnlyList<RecordingFault> faults,
        bool cutShortByHand)
    {
        Outcome = outcome;
        Coverage = coverage;
        Faults = faults;
        CutShortByHand = cutShortByHand;
    }

    public RecordingOutcome Outcome { get; }

    public double Coverage { get; }

    public IReadOnlyList<RecordingFault> Faults { get; }

    public bool CutShortByHand { get; }

    public static RecordingVerdict Of(
        RecordingOutcome outcome,
        double coverage,
        IReadOnlyList<RecordingFault> faults,
        bool cutShortByHand = false)
    {
        ArgumentNullException.ThrowIfNull(faults);

        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A recording ends in one of three ways.");
        }

        if (outcome is RecordingOutcome.Complete && cutShortByHand)
        {
            throw new ArgumentException(
                "A recording a person stopped before its window ended is not complete.",
                nameof(cutShortByHand));
        }

        if (faults.Count is 0 && !SaysWhyWithoutAFault(outcome, cutShortByHand))
        {
            throw new ArgumentException(
                $"A recording that ended {outcome} says why, in the classes the ledger holds.",
                nameof(faults));
        }

        return new RecordingVerdict(outcome, coverage, [.. faults], cutShortByHand);
    }

    public bool Names(RecordingFault fault) => Faults.Contains(fault);

    public IReadOnlyList<OutcomeDetail> Detail(DateTime noticedAt)
        => [.. Faults.Select(fault => new OutcomeDetail(fault, null, string.Empty, noticedAt))];

    private static bool SaysWhyWithoutAFault(RecordingOutcome outcome, bool cutShortByHand)
        => outcome is RecordingOutcome.Complete || (outcome is RecordingOutcome.Truncated && cutShortByHand);
}

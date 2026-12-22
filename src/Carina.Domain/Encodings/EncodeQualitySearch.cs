namespace Carina.Domain.Encodings;

public sealed record EncodeQualityTrial
{
    public EncodeQualityTrial(int quantiser, IReadOnlyList<double> deltas, double sizeRatio, double secondsPerMinute)
    {
        ArgumentNullException.ThrowIfNull(deltas);

        if (quantiser is < EncodeQualitySearch.Finest or > EncodeQualitySearch.Coarsest)
        {
            throw new ArgumentOutOfRangeException(
                nameof(quantiser),
                quantiser,
                $"A trial is made between {EncodeQualitySearch.Finest} and {EncodeQualitySearch.Coarsest}.");
        }

        if (deltas.Count != EncodeQualitySearch.Samples || deltas.Any(delta => !double.IsFinite(delta)))
        {
            throw new ArgumentException(
                $"A trial says how far each of the {EncodeQualitySearch.Samples} samples stands from the baseline, as a number.",
                nameof(deltas));
        }

        if (!double.IsFinite(sizeRatio) || sizeRatio <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeRatio), sizeRatio, "What a trial made has a size beside the baseline's.");
        }

        if (!double.IsFinite(secondsPerMinute) || secondsPerMinute < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(secondsPerMinute), secondsPerMinute, "A trial took some time, never less than none.");
        }

        Quantiser = quantiser;
        Deltas = [.. deltas];
        SizeRatio = sizeRatio;
        SecondsPerMinute = secondsPerMinute;
    }

    public int Quantiser { get; }

    public IReadOnlyList<double> Deltas { get; }

    public double SizeRatio { get; }

    public double SecondsPerMinute { get; }

    public bool Holds => Deltas.All(delta => delta >= EncodeQualitySearch.Tolerance);
}

public sealed record EncodeQualitySearch
{
    public const int Finest = 18;

    public const int Coarsest = 34;

    public const int Samples = 2;

    public const double Tolerance = -0.3;

    private EncodeQualitySearch(int low, int high, EncodeQualityTrial? held, EncodeQualityTrial? finestTried)
    {
        Low = low;
        High = high;
        Held = held;
        FinestTried = finestTried;
    }

    private int Low { get; }

    private int High { get; }

    private EncodeQualityTrial? Held { get; }

    private EncodeQualityTrial? FinestTried { get; }

    public int? Next => Low <= High ? (Low + High) / 2 : null;

    public bool ReachedTheBaseline => Held is not null;

    public EncodeQualityTrial? Chosen => Next is null ? Held ?? FinestTried : null;

    public static EncodeQualitySearch Begin() => new(Finest, Coarsest, null, null);

    public static double Delta(double made, double baseline)
    {
        if (!double.IsFinite(made) || !double.IsFinite(baseline))
        {
            throw new ArgumentException("A picture is compared with the baseline as two numbers.", nameof(made));
        }

        return Math.Round(made - baseline, 2, MidpointRounding.AwayFromZero);
    }

    public EncodeQualitySearch After(EncodeQualityTrial trial)
    {
        ArgumentNullException.ThrowIfNull(trial);

        if (Next is not { } asked || trial.Quantiser != asked)
        {
            throw new ArgumentException("A search is told about the trial it asked for, and about no other.", nameof(trial));
        }

        EncodeQualityTrial finest = FinestTried is { } tried && tried.Quantiser < trial.Quantiser ? tried : trial;

        return trial.Holds
            ? new EncodeQualitySearch(asked + 1, High, trial, finest)
            : new EncodeQualitySearch(Low, asked - 1, Held, finest);
    }
}

public static class EncodeQualityAlignment
{
    public static readonly IReadOnlyList<int> Leads = [0, 1, 2];

    public static int Best(IReadOnlyList<double> lumaByLead)
    {
        ArgumentNullException.ThrowIfNull(lumaByLead);

        if (lumaByLead.Count != Leads.Count || lumaByLead.Any(luma => !double.IsFinite(luma)))
        {
            throw new ArgumentException($"An alignment is chosen among {Leads.Count} readings, each a number.", nameof(lumaByLead));
        }

        int best = 0;

        for (int lead = 1; lead < lumaByLead.Count; lead++)
        {
            best = lumaByLead[lead] > lumaByLead[best] ? lead : best;
        }

        return Leads[best];
    }
}

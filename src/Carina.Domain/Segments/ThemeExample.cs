namespace Carina.Domain.Segments;

public sealed record ThemeExample
{
    public ThemeExample(IReadOnlyList<ThemeCandidate> candidates, int? answer, double weight)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count is 0)
        {
            throw new ArgumentException("An example has at least one candidate.", nameof(candidates));
        }

        if (answer < 0 || answer >= candidates.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(answer), answer, "The right answer is one of the candidates, or none of them.");
        }

        if (!double.IsFinite(weight) || weight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(weight), weight, "An example weighs more than nothing.");
        }

        Candidates = [.. candidates];
        Answer = answer;
        Weight = weight;
    }

    public IReadOnlyList<ThemeCandidate> Candidates { get; }

    public int? Answer { get; }

    public double Weight { get; init; }
}

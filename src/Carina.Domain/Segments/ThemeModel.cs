namespace Carina.Domain.Segments;

public sealed record ThemeAnswer(ThemePlace Place, double Chance);

public sealed class ThemeModel
{
    public static readonly int Clues = Enum.GetValues<ThemeClue>().Length;

    public ThemeModel(IReadOnlyList<double> weights, double intercept, IReadOnlyList<double> means, IReadOnlyList<double> deviations)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(means);
        ArgumentNullException.ThrowIfNull(deviations);

        if (new[] { weights, means, deviations }.Any(each => each.Count != Clues))
        {
            throw new ArgumentException($"A model has a weight, a mean and a deviation for each of the {Clues} clues.", nameof(weights));
        }

        if (!weights.Concat(means).Concat(deviations).Append(intercept).All(double.IsFinite) || deviations.Any(deviation => deviation <= 0))
        {
            throw new ArgumentException("A model is made of finite numbers, and its deviations are above 0.", nameof(weights));
        }

        Weights = [.. weights];
        Intercept = intercept;
        Means = [.. means];
        Deviations = [.. deviations];
    }

    public IReadOnlyList<double> Weights { get; }

    public double Intercept { get; }

    public IReadOnlyList<double> Means { get; }

    public IReadOnlyList<double> Deviations { get; }

    public static IReadOnlyList<double> Chances(IReadOnlyList<double> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);

        double highest = Math.Max(0, scores.DefaultIfEmpty(0).Max());
        double[] raised = [.. scores.Select(score => Math.Exp(score - highest))];
        double all = Math.Exp(-highest) + raised.Sum();

        return [.. raised.Select(each => each / all)];
    }

    public IReadOnlyList<double> Chances(IReadOnlyList<ThemeCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        double[] numbers = [.. Weights, Intercept];

        return Chances([.. candidates.Select(candidate => Standardised(candidate).Zip(numbers, (value, weight) => value * weight).Sum())]);
    }

    public double[] Standardised(ThemeCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        return [.. candidate.Clues.Select((clue, at) => (clue - Means[at]) / Deviations[at]), 1];
    }

    public ThemeAnswer? Answer(IReadOnlyList<ThemeCandidate> candidates)
    {
        IReadOnlyList<double> chances = Chances(candidates);
        ThemeAnswer[] answers =
        [
            .. candidates.Select(candidate => new ThemeAnswer(
                candidate.Place,
                candidates.Zip(chances).Where(other => other.First.Place.IsTheSameThemeAs(candidate.Place)).Sum(other => other.Second))),
        ];

        return answers.MaxBy(answer => answer.Chance) is { } likeliest
            ? answers.Zip(chances).Where(answer => answer.First.Place.IsTheSameThemeAs(likeliest.Place)).MaxBy(answer => answer.Second).First
            : null;
    }
}

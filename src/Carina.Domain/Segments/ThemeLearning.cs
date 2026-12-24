namespace Carina.Domain.Segments;

public static class ThemeLearning
{
    public const double Pull = 0.3;

    public const double PullOfTheIntercept = 0.001;

    private const int MostSteps = 100;

    private const double SmallestStep = 1e-6;

    private const double SmallestShare = 1e-10;

    private const double LeastGain = 1e-4;

    private const double SmallestDeviation = 1e-9;

    private static readonly double[] Pulls = [.. Enumerable.Repeat(Pull, ThemeModel.Clues), PullOfTheIntercept];

    public static ThemeModel Fit(IReadOnlyList<ThemeExample> examples)
    {
        ArgumentNullException.ThrowIfNull(examples);

        if (examples.Count is 0)
        {
            throw new ArgumentException("Nothing is learned without an example.", nameof(examples));
        }

        ThemeModel unlearned = Unlearned([.. examples.SelectMany(example => example.Candidates)]);
        Lesson[] lessons = [.. examples.Select(example => new Lesson([.. example.Candidates.Select(unlearned.Standardised)], example.Answer, example.Weight))];
        double[] at = new double[Pulls.Length];

        for (int taken = 0; taken < MostSteps; taken++)
        {
            double[] next = Stepped(at, lessons);
            double moved = next.Zip(at, (one, other) => Math.Abs(one - other)).Max();

            at = next;

            if (moved <= SmallestStep)
            {
                return new ThemeModel(at[..^1], at[^1], unlearned.Means, unlearned.Deviations);
            }
        }

        throw new InvalidOperationException($"The model did not settle within {MostSteps} steps.");
    }

    private static ThemeModel Unlearned(ThemeCandidate[] candidates)
    {
        double[] means = [.. Enumerable.Range(0, ThemeModel.Clues).Select(clue => candidates.Average(candidate => candidate.Clues[clue]))];
        IEnumerable<double> deviations = means.Select((mean, clue) => Math.Sqrt(candidates.Average(candidate => (candidate.Clues[clue] - mean) * (candidate.Clues[clue] - mean))));

        return new ThemeModel(new double[ThemeModel.Clues], 0, means, [.. deviations.Select(deviation => deviation > SmallestDeviation ? deviation : 1)]);
    }

    private static double[] Stepped(double[] at, Lesson[] lessons)
    {
        (double[] slope, double[,] curve) = Shape(at, lessons);
        double[] step = Solved(curve, slope);
        double cost = Cost(at, lessons);
        double gain = LeastGain * slope.Zip(step, (one, other) => one * other).Sum();
        double share = 1;
        double[] next = Moved(at, step, share);

        while (share > SmallestShare && Cost(next, lessons) > cost - (share * gain))
        {
            share /= 2;
            next = Moved(at, step, share);
        }

        return share > SmallestShare ? next : at;
    }

    private static double[] Moved(double[] at, double[] step, double share) => [.. at.Zip(step, (number, by) => number - (share * by))];

    private static double Cost(double[] at, Lesson[] lessons)
        => (at.Zip(Pulls, (number, pull) => pull * number * number).Sum() / 2) + lessons.Sum(lesson => lesson.Weight * lesson.Missed(at));

    private static (double[] Slope, double[,] Curve) Shape(double[] at, Lesson[] lessons)
    {
        double[] slope = [.. at.Zip(Pulls, (number, pull) => pull * number)];
        double[,] curve = new double[at.Length, at.Length];

        for (int number = 0; number < at.Length; number++)
        {
            curve[number, number] = Pulls[number];
        }

        foreach (Lesson lesson in lessons)
        {
            lesson.AddTo(slope, curve, at);
        }

        return (slope, curve);
    }

    private static double[] Solved(double[,] curve, double[] slope)
    {
        double[,] lower = Lower(curve, slope.Length);
        double[] half = new double[slope.Length];
        double[] step = new double[slope.Length];

        for (int row = 0; row < slope.Length; row++)
        {
            half[row] = (slope[row] - Enumerable.Range(0, row).Sum(at => lower[row, at] * half[at])) / lower[row, row];
        }

        for (int row = slope.Length - 1; row >= 0; row--)
        {
            step[row] = (half[row] - Enumerable.Range(row + 1, slope.Length - row - 1).Sum(at => lower[at, row] * step[at])) / lower[row, row];
        }

        return step;
    }

    private static double[,] Lower(double[,] curve, int count)
    {
        double[,] lower = new double[count, count];

        foreach ((int row, int column) in Enumerable.Range(0, count).SelectMany(row => Enumerable.Range(0, row + 1), (row, column) => (row, column)))
        {
            double left = curve[row, column] - Enumerable.Range(0, column).Sum(at => lower[row, at] * lower[column, at]);

            lower[row, column] = row == column ? Math.Sqrt(left) : left / lower[column, column];
        }

        return lower;
    }

    private sealed record Lesson(double[][] Candidates, int? Answer, double Weight)
    {
        public double Missed(double[] at)
        {
            double[] scores = Scores(at);
            double highest = Math.Max(0, scores.Max());

            return highest + Math.Log(Math.Exp(-highest) + scores.Sum(score => Math.Exp(score - highest))) - (Answer is int right ? scores[right] : 0);
        }

        public void AddTo(double[] slope, double[,] curve, double[] at)
        {
            IReadOnlyList<double> chances = ThemeModel.Chances(Scores(at));
            double[] mean = new double[at.Length];

            foreach ((double[] candidate, double chance) in Candidates.Zip(chances))
            {
                Add(mean, candidate, chance);
                AddSquare(curve, candidate, Weight * chance);
            }

            Add(slope, mean, Weight);
            AddSquare(curve, mean, -Weight);

            if (Answer is int right)
            {
                Add(slope, Candidates[right], -Weight);
            }
        }

        private static void Add(double[] sum, double[] numbers, double times)
        {
            for (int number = 0; number < sum.Length; number++)
            {
                sum[number] += times * numbers[number];
            }
        }

        private static void AddSquare(double[,] sum, double[] numbers, double times)
        {
            for (int one = 0; one < numbers.Length; one++)
            {
                for (int other = 0; other < numbers.Length; other++)
                {
                    sum[one, other] += times * numbers[one] * numbers[other];
                }
            }
        }

        private double[] Scores(double[] at) => [.. Candidates.Select(candidate => candidate.Zip(at, (value, weight) => value * weight).Sum())];
    }
}

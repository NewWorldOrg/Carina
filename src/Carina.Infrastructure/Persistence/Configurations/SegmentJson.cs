using System.Text.Json;
using System.Text.Json.Serialization;

using Carina.Domain.Segments;

using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Carina.Infrastructure.Persistence.Configurations;

internal static class SegmentJson
{
    public const int SecondDigits = 2;

    public static string Written(AdoptedModel adopted)
        => Serialised(new ModelShape(
            [.. adopted.Kinds],
            adopted.Model.Intercept,
            Enum.GetValues<ThemeClue>().ToDictionary(
                clue => clue.ToString(),
                clue => new ClueShape(adopted.Model.Weights[(int)clue], adopted.Model.Means[(int)clue], adopted.Model.Deviations[(int)clue]))));

    public static AdoptedModel Model(string stored)
    {
        ModelShape shape = Deserialised<ModelShape>(stored);
        ClueShape[] clues = [.. Enum.GetValues<ThemeClue>().Select(clue => shape.Clues[clue.ToString()])];

        return new AdoptedModel(
            new ThemeModel([.. clues.Select(clue => clue.Weight)], shape.Intercept, [.. clues.Select(clue => clue.Mean)], [.. clues.Select(clue => clue.Deviation)]),
            shape.Kinds);
    }

    public static string Written(LearningFigures figures) => Serialised(new FiguresShape(TriedShape.Of(figures.Opening), TriedShape.Of(figures.Ending)));

    public static LearningFigures Figures(string stored)
    {
        FiguresShape shape = Deserialised<FiguresShape>(stored);

        return new LearningFigures(shape.Opening?.Read(), shape.Ending?.Read());
    }

    public static string Written(IReadOnlyList<SegmentSpan> segments)
        => Serialised(segments.Select(segment => new SpanShape(Seconds(segment.Starts), Seconds(segment.Ends), segment.Kind, segment.Probability)).ToList());

    public static IReadOnlyList<SegmentSpan> Segments(string stored)
        => [.. Deserialised<List<SpanShape>>(stored).Select(shape => new SegmentSpan(At(shape.StartsAtSec), At(shape.EndsAtSec), shape.Kind, shape.Probability))];

    public static string Written(IReadOnlyList<TimeSpan> seconds) => Serialised(seconds.Select(Seconds).ToList());

    public static IReadOnlyList<TimeSpan> Seconds(string stored) => [.. Deserialised<List<double>>(stored).Select(At)];

    public static ValueComparer<T> ComparedAsWritten<T>(Func<T, string> written)
        where T : class
        => new(
            (left, right) => left == right || (left != null && right != null && written(left) == written(right)),
            value => StringComparer.Ordinal.GetHashCode(written(value)),
            value => value);

    private static double Seconds(TimeSpan at) => Math.Round(at.TotalSeconds, SecondDigits, MidpointRounding.AwayFromZero);

    private static TimeSpan At(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero));

    private static string Serialised<T>(T shape) => JsonSerializer.Serialize(shape, ProgrammeJson.Options);

    private static T Deserialised<T>(string stored)
        => JsonSerializer.Deserialize<T>(stored, ProgrammeJson.Options)
           ?? throw new JsonException($"A segment table keeps a {typeof(T).Name} where it found null.");

    private sealed record ModelShape(List<SegmentKind> Kinds, double Intercept, Dictionary<string, ClueShape> Clues);

    private sealed record ClueShape(double Weight, double Mean, double Deviation);

    private sealed record FiguresShape(TriedShape? Opening, TriedShape? Ending);

    private sealed record TriedShape(int Right, int Series, double RightShare)
    {
        public static TriedShape? Of(ThemeFigures? figures) => figures is null ? null : new(figures.Right, figures.Series, figures.RightShare);

        public ThemeFigures Read() => new(Right, Series, RightShare);
    }

    private sealed record SpanShape(
        double StartsAtSec,
        double EndsAtSec,
        SegmentKind Kind,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Probability);
}

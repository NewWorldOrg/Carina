using Carina.Domain.Segments;

namespace Carina.TestSupport;

public static class HandMadeModels
{
    public static AdoptedModel ForBothThemes { get; } = Answering(2, SegmentKind.Opening, SegmentKind.Ending);

    public static AdoptedModel Answering(double score, params SegmentKind[] kinds)
        => new(new ThemeModel(Alike(0), score, Alike(0), Alike(1)), kinds);

    private static double[] Alike(double each) => [.. Enumerable.Repeat(each, ThemeModel.Clues)];
}

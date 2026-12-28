namespace Carina.Domain.Segments;

public static class LetterRanking
{
    public const float Outline = 0.7f;

    public const float Faintest = 6;

    private const int LettersAtOnce = 32;

    private static readonly (int Letter, int Outline)[] Drawn = [(0, 2), (0, 4), (1, 5)];

    private static readonly double[] Zooms = [0.9, 0.97, 1.04, 1.11];

    private static readonly int[] Shifts = [-1, 0, 1];

    public static IReadOnlyList<int> Of(IReadOnlyList<LetterSeen> seen, LetterShapes shapes, int lowest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentOutOfRangeException.ThrowIfLessThan(lowest, 1);

        Ranked[] ranked = [.. seen.Select(letter => new Ranked(ViewsOf(letter, shapes), DrawingsOf(shapes[letter.Letter])))];

        for (int letter = 0; letter < shapes.Letters.Length && ranked.Any(one => one.Rank <= lowest); letter++)
        {
            if (letter % LettersAtOnce is 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            float[][] drawn = DrawingsOf(shapes[letter]);

            foreach (Ranked one in ranked.Where(one => one.Rank <= lowest))
            {
                one.StandBeside(drawn);
            }
        }

        return [.. ranked.Select(one => one.Rank)];
    }

    private static float[][] ViewsOf(LetterSeen letter, LetterShapes shapes)
        => [.. Zooms.SelectMany(zoom => Shifts.SelectMany(down => Shifts.Select(across => View(letter, shapes, zoom, across * letter.Shift, down * letter.Shift))))];

    private static float[] View(LetterSeen letter, LetterShapes shapes, double zoom, double across, double down)
    {
        double size = letter.Size * shapes.Side / shapes.Size * zoom;

        return LetterVectors.Normal(letter.Picture.Area(letter.CentreX + across - (size / 2), letter.CentreY + down - (size / 2), size, shapes.Side), Faintest * shapes.Side);
    }

    private static float[][] DrawingsOf(GreyPicture shape)
        => [.. Drawn.Select(reach => Drawing(Thickened(shape, reach.Letter), Thickened(shape, reach.Outline)))];

    private static float[] Drawing(byte[] letter, byte[] outline)
    {
        float[] drawing = new float[letter.Length];

        for (int at = 0; at < drawing.Length; at++)
        {
            drawing[at] = (letter[at] * (1 + Outline)) - (outline[at] * Outline);
        }

        return LetterVectors.Normal(drawing, 1);
    }

    private static byte[] Thickened(GreyPicture shape, int reach)
    {
        byte[] thickened = shape.Lights.ToArray();
        int around = (int)Math.Sqrt(reach);

        for (int down = -around; down <= around; down++)
        {
            int across = (int)Math.Sqrt(reach - (down * down));

            for (int y = Math.Max(0, -down); y < Math.Min(shape.Height, shape.Height - down); y++)
            {
                Spread(shape.Lights.Slice(y * shape.Width, shape.Width), thickened.AsSpan((y + down) * shape.Width, shape.Width), across);
            }
        }

        return thickened;
    }

    private static void Spread(ReadOnlySpan<byte> row, Span<byte> onto, int across)
    {
        for (int at = 0; at < row.Length; at++)
        {
            byte light = row[at];

            for (int to = Math.Max(0, at - across); light > 0 && to <= Math.Min(row.Length - 1, at + across); to++)
            {
                onto[to] = Math.Max(onto[to], light);
            }
        }
    }

    private sealed class Ranked(float[][] views, float[][] itself)
    {
        private readonly float likeness = Likest(views, itself);

        public int Rank { get; private set; } = 1;

        public void StandBeside(float[][] drawn) => Rank += Likest(views, drawn) > likeness ? 1 : 0;

        private static float Likest(float[][] views, float[][] drawn)
        {
            float likest = -1;

            foreach (float[] view in views)
            {
                foreach (float[] drawing in drawn)
                {
                    likest = Math.Max(likest, LetterVectors.Dot(view, drawing));
                }
            }

            return likest;
        }
    }
}

public sealed record LetterSeen(GreyPicture Picture, char Letter, double CentreX, double CentreY, double Size, double Shift);

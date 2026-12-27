namespace Carina.Domain.Segments;

public sealed class LetterEdges
{
    public const int Width = 640;

    public const int Height = 360;

    public const int Margin = 8;

    public const float Strongest = 160;

    public const float Faintest = 8;

    private readonly float[] edges;

    private readonly double[] sums;

    private readonly double[] squares;

    private LetterEdges(float[] edges)
    {
        this.edges = edges;
        sums = Summed(edges, edge => edge);
        squares = Summed(edges, edge => (double)edge * edge);
    }

    public static int SideOf(int size) => size + Margin;

    public static LetterEdges Of(GreyPicture picture) => new(EdgesOf(Shrunk(picture), Width));

    public static float[] Template(LetterShapes shapes, char letter, int size)
    {
        ArgumentNullException.ThrowIfNull(shapes);

        int side = SideOf(size);
        double whole = (double)side * shapes.Size / size;
        double from = (shapes.Side - whole) / 2;

        return LetterVectors.Normal(EdgesOf(shapes[letter].Area(from, from, whole, side), side), 1);
    }

    public float[] LikenessAlong(int y, float[] template, int side)
    {
        ArgumentNullException.ThrowIfNull(template);

        float[] along = new float[Width - side + 1];

        for (int row = 0; row < side; row++)
        {
            LetterVectors.AddDots(along, edges.AsSpan((y + row) * Width, Width), template.AsSpan(row * side, side));
        }

        for (int x = 0; x < along.Length; x++)
        {
            along[x] /= SpreadAt(x, y, side);
        }

        return along;
    }

    public float LikenessAt(int x, int y, float[] template, int side)
    {
        ArgumentNullException.ThrowIfNull(template);

        float total = 0;

        for (int row = 0; row < side; row++)
        {
            total += LetterVectors.Dot(template.AsSpan(row * side, side), edges.AsSpan(((y + row) * Width) + x, side));
        }

        return total / SpreadAt(x, y, side);
    }

    private float SpreadAt(int x, int y, int side)
    {
        double sum = Within(sums, x, y, side);
        double spread = Within(squares, x, y, side) - (sum * sum / (side * side));

        return Math.Max((float)Math.Sqrt(Math.Max(spread, 0)), Faintest * side);
    }

    private static double Within(double[] summed, int x, int y, int side)
    {
        const int Row = Width + 1;

        return summed[((y + side) * Row) + x + side] - summed[(y * Row) + x + side] - summed[((y + side) * Row) + x] + summed[(y * Row) + x];
    }

    private static double[] Summed(float[] edges, Func<float, double> of)
    {
        const int Row = Width + 1;
        double[] summed = new double[Row * (Height + 1)];

        for (int at = 0; at < edges.Length; at++)
        {
            int to = (((at / Width) + 1) * Row) + (at % Width) + 1;

            summed[to] = of(edges[at]) + summed[to - 1] + summed[to - Row] - summed[to - Row - 1];
        }

        return summed;
    }

    private static float[] Shrunk(GreyPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        int by = picture.Width / Width;

        if (by < 1 || picture.Width != Width * by || picture.Height != Height * by)
        {
            throw new ArgumentException($"Letters are looked for in a picture some whole times {Width} by {Height}.", nameof(picture));
        }

        ReadOnlySpan<byte> lights = picture.Lights;
        float[] shrunk = new float[Width * Height];

        for (int at = 0; at < lights.Length; at++)
        {
            shrunk[(at / picture.Width / by * Width) + (at % picture.Width / by)] += lights[at] / (float)(by * by);
        }

        return shrunk;
    }

    private static float[] EdgesOf(float[] lights, int width)
    {
        float[] edges = new float[lights.Length];

        for (int at = 0; at < lights.Length; at++)
        {
            int x = at % width;
            float across = x > 0 && x < width - 1 ? lights[at + 1] - lights[at - 1] : 0;
            float down = at >= width && at < lights.Length - width ? lights[at + width] - lights[at - width] : 0;

            edges[at] = Math.Min(MathF.Sqrt((across * across) + (down * down)), Strongest);
        }

        return edges;
    }
}

namespace Carina.Domain.Segments;

public sealed class GreyPicture
{
    private readonly ReadOnlyMemory<byte> lights;

    public GreyPicture(int width, int height, ReadOnlyMemory<byte> lights)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);

        if (lights.Length != width * height)
        {
            throw new ArgumentException($"A picture of {width} by {height} holds one light for each point.", nameof(lights));
        }

        Width = width;
        Height = height;
        this.lights = lights;
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlySpan<byte> Lights => lights.Span;

    public float[] Area(double left, double top, double size, int into)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(into, 1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);

        Share[][] across = SharesOf(left, size, into, Width);
        Share[][] down = SharesOf(top, size, into, Height);
        float[] averaged = new float[into * into];

        for (int at = 0; at < averaged.Length; at++)
        {
            averaged[at] = Average(across[at % into], down[at / into]);
        }

        return averaged;
    }

    private float Average(Share[] across, Share[] down)
    {
        ReadOnlySpan<byte> points = Lights;
        float total = 0;

        foreach (Share row in down)
        {
            float along = 0;

            foreach (Share column in across)
            {
                along += points[(row.At * Width) + column.At] * column.Part;
            }

            total += along * row.Part;
        }

        return total;
    }

    private static Share[][] SharesOf(double from, double size, int into, int length)
        => [.. Enumerable.Range(0, into).Select(at => SharesOf(from + (at * size / into), from + ((at + 1) * size / into), length))];

    private static Share[] SharesOf(double from, double to, int length)
    {
        int first = Math.Max(0, (int)Math.Floor(from));
        int end = Math.Min(length, (int)Math.Ceiling(to));

        return
        [
            .. Enumerable.Range(first, Math.Max(0, end - first))
                .Select(at => new Share(at, (float)((Math.Min(to, at + 1) - Math.Max(from, at)) / (to - from))))
                .Where(share => share.Part > 0),
        ];
    }

    private readonly record struct Share(int At, float Part);
}

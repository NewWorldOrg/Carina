using Carina.Domain.Segments;

namespace Carina.TestSupport;

public sealed class PaintedPicture
{
    public const int Width = 1920;

    public const int Height = 1080;

    private const int White = 235;

    private const int OutlineReach = 4;

    private readonly byte[] lights;

    private PaintedPicture(byte[] lights) => this.lights = lights;

    public static PaintedPicture Plain(byte light) => new([.. Enumerable.Repeat(light, Width * Height)]);

    public static PaintedPicture Busy(int seed)
    {
        byte[] lights = new byte[Width * Height];

        for (int at = 0; at < lights.Length; at++)
        {
            int x = at % Width / 40;
            int y = at / Width / 24;

            lights[at] = (byte)(40 + ((((x * 7919) + (y * 104_729) + (seed * 1_299_709)) & 0xFFFF) * 31 % 150));
        }

        return new PaintedPicture(lights);
    }

    public PaintedPicture Write(string text, int centreX, int centreY, int size, double apart = 1.8, bool outlined = true)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach ((int at, char letter) in text.Index())
        {
            Write(letter, centreX + (int)(at * size * apart), centreY, size, outlined);
        }

        return this;
    }

    public GreyPicture Taken() => new(Width, Height, lights);

    public byte[] Bytes() => [.. lights];

    private void Write(char letter, int centreX, int centreY, int size, bool outlined)
    {
        LetterShapes shapes = LetterShapes.OfTheSponsors.Letters.Contains(letter, StringComparison.Ordinal) ? LetterShapes.OfTheSponsors : LetterShapes.All;
        int side = shapes.Side * size / shapes.Size;
        float[] drawn = shapes[letter].Area(0, 0, shapes.Side, side);

        for (int at = 0; at < drawn.Length; at++)
        {
            int on = ((centreY - (side / 2) + (at / side)) * Width) + centreX - (side / 2) + (at % side);
            float edge = outlined ? Around(drawn, at, side) : 0;

            lights[on] = (byte)((((lights[on] * (255 - edge)) / 255 * (255 - drawn[at])) + (White * drawn[at])) / 255);
        }
    }

    private static float Around(float[] drawn, int at, int side)
        => Enumerable.Range(-OutlineReach, (OutlineReach * 2) + 1)
            .SelectMany(down => Enumerable.Range(-OutlineReach, (OutlineReach * 2) + 1), (down, across) => (Down: down, Across: across))
            .Where(step => (step.Down * step.Down) + (step.Across * step.Across) <= OutlineReach * OutlineReach)
            .Select(step => (X: (at % side) + step.Across, Y: (at / side) + step.Down))
            .Where(point => point.X >= 0 && point.X < side && point.Y >= 0 && point.Y < side)
            .Max(point => drawn[(point.Y * side) + point.X]);
}

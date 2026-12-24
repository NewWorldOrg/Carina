using Carina.Domain.Encodings;

namespace Carina.Domain.Segments;

public static class CornerOutline
{
    public const int Block = 4;

    public const int Corners = 4;

    public const int Columns = WatermarkFrame.CornerWidth / Block;

    public const int Rows = (WatermarkFrame.CornerHeight + Block - 1) / Block;

    public const int BlocksInACorner = Columns * Rows;

    public const int Bits = Corners * BlocksInACorner;

    public const int Bytes = (Bits + 7) / 8;

    public const int EdgesInABlock = 2;

    public const int PerChunk = LearningData.ChunkSeconds;

    public static IReadOnlyList<int> BlocksOffTheScreensEdge { get; } = [.. Enumerable.Range(0, Bits).Where(block => !IsOnTheScreensEdge(block))];

    public static void Draw(ReadOnlySpan<byte> frame, Span<byte> outline)
    {
        WatermarkFrame.Sized(frame);
        Sized(outline.Length);

        outline.Clear();

        for (int block = 0; block < Bits; block++)
        {
            if (Edged(frame, block))
            {
                outline[block >> 3] |= (byte)(1 << (block & 7));
            }
        }
    }

    public static bool IsOn(ReadOnlySpan<byte> outline, int corner, int column, int row)
    {
        Sized(outline.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(corner);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(corner, Corners);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, Columns);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Rows);

        return IsOn(outline, (corner * BlocksInACorner) + (row * Columns) + column);
    }

    public static bool IsOn(ReadOnlySpan<byte> outline, int block) => (outline[block >> 3] & (1 << (block & 7))) is not 0;

    public static bool AreWithin(int one, int other, int blocks)
        => one / BlocksInACorner == other / BlocksInACorner
           && Math.Abs((one % Columns) - (other % Columns)) <= blocks
           && Math.Abs((one / Columns) - (other / Columns)) <= blocks;

    private static bool IsOnTheScreensEdge(int block)
    {
        int corner = block / BlocksInACorner;
        int column = block % Columns;
        int row = block % BlocksInACorner / Columns;

        return column == (corner % 2 is 0 ? 0 : Columns - 1) || row == (corner / 2 is 0 ? 0 : Rows - 1);
    }

    private static bool Edged(ReadOnlySpan<byte> frame, int block)
    {
        int corner = block / BlocksInACorner;
        int row = block % BlocksInACorner / Columns;
        int column = block % Columns;
        int left = ((corner % 2) * (WatermarkFrame.Width - WatermarkFrame.CornerWidth)) + (column * Block);
        int cornerTop = (corner / 2) * (WatermarkFrame.Height - WatermarkFrame.CornerHeight);
        int top = cornerTop + (row * Block);
        int bottom = Math.Min(top + Block, cornerTop + WatermarkFrame.CornerHeight);
        int edges = 0;

        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < left + Block; x++)
            {
                if (WatermarkFrame.IsEdge(frame, WatermarkFrame.At(x, y)) && ++edges >= EdgesInABlock)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void Sized(int length)
    {
        if (length != Bytes)
        {
            throw new ArgumentException($"A corner outline is {Bytes} bytes, and this one is {length}.");
        }
    }
}

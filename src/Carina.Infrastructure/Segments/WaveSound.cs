using System.Buffers.Binary;

namespace Carina.Infrastructure.Segments;

public static class WaveSound
{
    private const int BeforeTheChunks = 12;

    private const int ChunkHeader = 8;

    public static bool IsEmpty(ReadOnlySpan<byte> file)
    {
        long at = BeforeTheChunks;

        while (at + ChunkHeader <= file.Length)
        {
            ReadOnlySpan<byte> chunk = file[(int)at..];

            if (chunk.StartsWith("data"u8))
            {
                return chunk.Length is ChunkHeader;
            }

            long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[sizeof(uint)..]);

            at += ChunkHeader + size + (size % 2);
        }

        return false;
    }
}

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Carina.Domain.Segments;

public sealed class LetterShapes
{
    private const int HeaderLength = 3;

    private const int LightsInAHalfByte = 17;

    private static readonly Lazy<LetterShapes> Every = new(() => Read("letters-24.gz", 24));

    private static readonly Lazy<LetterShapes> Named = new(() => Read("letters-96.gz", 96));

    private readonly byte[] lights;

    private LetterShapes(string letters, int side, int size, byte[] lights)
    {
        Letters = letters;
        Side = side;
        Size = size;
        this.lights = lights;
    }

    public static LetterShapes All => Every.Value;

    public static LetterShapes OfTheSponsors => Named.Value;

    public string Letters { get; }

    public int Side { get; }

    public int Size { get; }

    public GreyPicture this[int letter] => new(Side, Side, lights.AsMemory(letter * Side * Side, Side * Side));

    public GreyPicture this[char letter]
        => Letters.IndexOf(letter, StringComparison.Ordinal) is >= 0 and int at
            ? this[at]
            : throw new ArgumentOutOfRangeException(nameof(letter), letter, "No shape of this letter is kept.");

    private static LetterShapes Read(string name, int size)
    {
        using Stream kept = typeof(LetterShapes).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The shapes of letters are not carried as {name}.");
        using GZipStream opened = new(kept, CompressionMode.Decompress);
        byte[] header = new byte[HeaderLength];

        opened.ReadExactly(header);

        int side = header[0];
        int count = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
        byte[] letters = new byte[count * sizeof(char)];
        byte[] halves = new byte[count * side * side / 2];

        opened.ReadExactly(letters);
        opened.ReadExactly(halves);

        return new LetterShapes(Encoding.Unicode.GetString(letters), side, size, [.. halves.SelectMany(Both)]);
    }

    private static byte[] Both(byte halves) => [(byte)((halves >> 4) * LightsInAHalfByte), (byte)((halves & 0x0F) * LightsInAHalfByte)];
}

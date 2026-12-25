using System.Collections.Concurrent;

namespace Carina.TestSupport;

public static class SyntheticFilm
{
    private const int MomentsASecond = 10;

    private const int Moments = 50_000;

    private const double CutAtAMoment = 0.05;

    private const double MovementKept = 0.7;

    private const int SoundFrames = 320_000;

    private static readonly ConcurrentDictionary<int, byte[]> Films = [];

    private static readonly ConcurrentDictionary<int, uint[]> Sounds = [];

    public static byte BrightnessAt(double second, int film = 0)
        => Films.GetOrAdd(film, Filmed)[(int)Math.Floor((second * MomentsASecond) + 1e-6)];

    public static ReadOnlySpan<uint> SoundOf(int film) => Sounds.GetOrAdd(film, Sounded);

    private static uint[] Sounded(int film)
    {
        Random random = new(film + 1);

        return [.. Enumerable.Range(0, SoundFrames).Select(_ => (uint)random.NextInt64(uint.MaxValue))];
    }

    private static byte[] Filmed(int film)
    {
        Random random = new(film + 1);
        byte[] light = new byte[Moments];
        double scene = 140;
        double movement = 0;

        for (int moment = 0; moment < Moments; moment++)
        {
            scene = random.NextDouble() < CutAtAMoment ? random.Next(125, 156) : scene;
            movement = (MovementKept * movement) + random.Next(-6, 7);
            light[moment] = (byte)Math.Round(scene + movement);
        }

        return light;
    }
}

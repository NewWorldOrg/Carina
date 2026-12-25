namespace Carina.Domain.Segments;

public enum FilmLikeness : byte
{
    Untold,
    Unlike,
    Alike,
}

public static class FilmLight
{
    public const float MovesAlike = 0.8f;

    public const float LeastMoved = 2;

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    public static float[] Sampled(ReadOnlySpan<PlacedFrame> frames, TimeSpan from, TimeSpan step, int samples)
    {
        float[] light = new float[samples];
        int next = FirstAfter(frames, from);

        for (int sample = 0; sample < samples; sample++)
        {
            TimeSpan at = from + (step * sample);

            while (next < frames.Length && frames[next].At <= at)
            {
                next++;
            }

            light[sample] = next is 0 ? 0 : frames[next - 1].Light.Brightness;
        }

        return light;
    }

    public static float Mean(ReadOnlySpan<float> window)
    {
        float total = 0;

        foreach (float light in window)
        {
            total += light;
        }

        return total / window.Length;
    }

    public static float Spread(ReadOnlySpan<float> window, float mean)
    {
        float spread = 0;

        foreach (float light in window)
        {
            spread += (light - mean) * (light - mean);
        }

        return spread;
    }

    public static float Together(ReadOnlySpan<float> one, ReadOnlySpan<float> other)
    {
        float together = 0;

        for (int at = 0; at < one.Length; at++)
        {
            together += one[at] * other[at];
        }

        return together;
    }

    public static bool Moves(float spread, int samples, float least = LeastMoved) => spread >= least * least * samples;

    public static FilmLikeness Compared(float together, float one, float other, int samples, float least = LeastMoved)
        => (Moves(one, samples, least), Moves(other, samples, least)) switch
        {
            (false, false) => FilmLikeness.Untold,
            (true, true) when together >= MovesAlike * MathF.Sqrt(one * other) => FilmLikeness.Alike,
            _ => FilmLikeness.Unlike,
        };

    public static int FirstAfter(ReadOnlySpan<PlacedFrame> frames, TimeSpan at)
    {
        int first = 0;
        int end = frames.Length;

        while (first < end)
        {
            int middle = (first + end) / 2;

            (first, end) = frames[middle].At <= at ? (middle + 1, end) : (first, middle);
        }

        return first;
    }
}

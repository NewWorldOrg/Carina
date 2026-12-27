using System.Numerics;
using System.Runtime.InteropServices;

namespace Carina.Domain.Segments;

public static class LetterVectors
{
    private const int AtOnce = 4;

    public static float Dot(ReadOnlySpan<float> one, ReadOnlySpan<float> other)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(other.Length, one.Length, nameof(other));

        ReadOnlySpan<Vector<float>> wide = MemoryMarshal.Cast<float, Vector<float>>(one);
        ReadOnlySpan<Vector<float>> with = MemoryMarshal.Cast<float, Vector<float>>(other);
        Vector<float> total = Vector<float>.Zero;

        for (int at = 0; at < wide.Length; at++)
        {
            total = Vector.FusedMultiplyAdd(wide[at], with[at], total);
        }

        float dot = Vector.Sum(total);

        for (int at = wide.Length * Vector<float>.Count; at < one.Length; at++)
        {
            dot += one[at] * other[at];
        }

        return dot;
    }

    public static void AddDots(Span<float> to, ReadOnlySpan<float> values, ReadOnlySpan<float> weights)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(values.Length, to.Length + weights.Length - 1, nameof(values));

        int step = Vector<float>.Count * AtOnce;
        int at = 0;

        for (; at <= to.Length - step; at += step)
        {
            AddDotsAtOnce(MemoryMarshal.Cast<float, Vector<float>>(to.Slice(at, step)), ref MemoryMarshal.GetReference(values[at..]), weights);
        }

        for (; at < to.Length; at++)
        {
            to[at] += Dot(values.Slice(at, weights.Length), weights);
        }
    }

    public static float[] Normal(ReadOnlySpan<float> values, float faintest)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(faintest);

        float total = 0;

        foreach (float value in values)
        {
            total += value;
        }

        float[] normal = new float[values.Length];

        for (int at = 0; at < values.Length; at++)
        {
            normal[at] = values[at] - (total / values.Length);
        }

        float length = Math.Max(MathF.Sqrt(Dot(normal, normal)), faintest);

        for (int at = 0; at < normal.Length; at++)
        {
            normal[at] /= length;
        }

        return normal;
    }

    private static void AddDotsAtOnce(Span<Vector<float>> to, ref float values, ReadOnlySpan<float> weights)
    {
        nuint one = (nuint)Vector<float>.Count;
        Vector<float> first = to[0];
        Vector<float> second = to[1];
        Vector<float> third = to[2];
        Vector<float> fourth = to[3];

        for (int at = 0; at < weights.Length; at++)
        {
            Vector<float> weight = new(weights[at]);
            nuint from = (nuint)at;

            first = Vector.FusedMultiplyAdd(weight, Vector.LoadUnsafe(ref values, from), first);
            second = Vector.FusedMultiplyAdd(weight, Vector.LoadUnsafe(ref values, from + one), second);
            third = Vector.FusedMultiplyAdd(weight, Vector.LoadUnsafe(ref values, from + (one * 2)), third);
            fourth = Vector.FusedMultiplyAdd(weight, Vector.LoadUnsafe(ref values, from + (one * 3)), fourth);
        }

        to[0] = first;
        to[1] = second;
        to[2] = third;
        to[3] = fourth;
    }
}

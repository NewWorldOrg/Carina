using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class LetterVectorsTests
{
    [Theory(DisplayName = "values are multiplied and added one by one, whatever their number")]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(16)]
    [InlineData(37)]
    public void ValuesAreMultipliedAndAdded(int count)
    {
        float[] one = [.. Enumerable.Range(1, count).Select(value => (float)value)];
        float[] other = [.. Enumerable.Range(1, count).Select(value => (float)(value % 5))];
        float[] values = [.. Enumerable.Range(1, count + 2).Select(value => (float)(value % 7))];
        float[] added = [.. one];

        LetterVectors.AddDots(added, values, [3, 1, 2]);

        Assert.Equal(one.Zip(other, (left, right) => left * right).Sum(), LetterVectors.Dot(one, other), 1);
        Assert.Equal(one.Select((value, at) => value + (values[at] * 3) + values[at + 1] + (values[at + 2] * 2)), added);
        Assert.Throws<ArgumentOutOfRangeException>(() => LetterVectors.AddDots(new float[count], values, new float[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => LetterVectors.Dot(one, values));
    }

    [Fact(DisplayName = "values made normal lie around nothing with the length of one, and faint ones stay fainter")]
    public void ValuesAreMadeNormal()
    {
        Assert.Equal([-0.7071f, 0.7071f], LetterVectors.Normal([10, 20], 1).Select(value => MathF.Round(value, 4)));
        Assert.Equal([-0.05f, 0.05f], LetterVectors.Normal([10, 20], 100).Select(value => MathF.Round(value, 4)));
        Assert.Equal([0f, 0f], LetterVectors.Normal([10, 10], 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LetterVectors.Normal([10, 20], 0));
    }
}

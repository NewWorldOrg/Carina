using Carina.Domain.Base;

namespace Carina.Domain.Segments;

public sealed class SegmentModelVersion
{
    public const int FirstNumber = 1;

    private SegmentModelVersion()
    {
    }

    public int Number { get; private set; }

    public DateTime MadeAt { get; private set; }

    public AdoptedModel? Model { get; private set; }

    public static SegmentModelVersion Rehydrate(int number, DateTime madeAt, AdoptedModel? model = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, FirstNumber);

        return new SegmentModelVersion
        {
            Number = number,
            MadeAt = UtcTimes.Required(madeAt, nameof(madeAt)),
            Model = model,
        };
    }
}

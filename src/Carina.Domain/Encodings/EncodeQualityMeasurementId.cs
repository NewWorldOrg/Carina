using Carina.Domain.Base;

namespace Carina.Domain.Encodings;

public sealed class EncodeQualityMeasurementId : CommonValueObject<Guid>
{
    public EncodeQualityMeasurementId(Guid value)
        : base(Validated(value))
    {
    }

    public static EncodeQualityMeasurementId New() => new(Guid.NewGuid());

    private static Guid Validated(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("A measurement id cannot be empty.", nameof(value));
        }

        return value;
    }
}

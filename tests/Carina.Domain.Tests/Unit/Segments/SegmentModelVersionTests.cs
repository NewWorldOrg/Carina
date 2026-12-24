using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SegmentModelVersionTests
{
    private static readonly DateTime Noon = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "BR-CS-003: a version carries its number, when it was made and the model it answers with, which the first has none of")]
    public void AVersionCarriesItsModel()
    {
        SegmentModelVersion first = SegmentModelVersion.Rehydrate(SegmentModelVersion.FirstNumber, Noon);
        SegmentModelVersion learned = SegmentModelVersion.Rehydrate(4, Noon.AddDays(3), HandMadeModels.ForBothThemes);

        Assert.Equal((1, Noon, (AdoptedModel?)null), (first.Number, first.MadeAt, first.Model));
        Assert.Equal((4, Noon.AddDays(3), HandMadeModels.ForBothThemes), (learned.Number, learned.MadeAt, learned.Model));
    }

    [Fact(DisplayName = "BR-CS-003: versions are numbered from one, and made in universal time")]
    public void VersionsAreNumberedFromOne()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentModelVersion.Rehydrate(0, Noon));
        Assert.Throws<ArgumentException>(() => SegmentModelVersion.Rehydrate(1, DateTime.SpecifyKind(Noon, DateTimeKind.Local)));
    }
}

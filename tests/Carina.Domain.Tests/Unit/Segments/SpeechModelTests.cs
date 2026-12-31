using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelTests
{
    [Fact(DisplayName = "a model is as large as its files together")]
    public void AModelIsAsLargeAsItsFilesTogether()
    {
        SpeechModel model = MadeUpSpeechModels.Of("first", parts: ["encoder", "decoder"]);

        Assert.Equal(2, model.Files.Count);
        Assert.Equal(model.Files[0].Bytes + model.Files[1].Bytes, model.Bytes);
    }

    [Fact(DisplayName = "a model holds at least one file, and a name its words can be kept under")]
    public void AModelHoldsAtLeastOneFileAndAName()
    {
        SpeechModelId id = new("first");

        Assert.Throws<ArgumentException>(() => new SpeechModel(id, "first+1", [], true));
        Assert.Throws<ArgumentException>(() => new SpeechModel(id, " ", MadeUpSpeechModels.First.Files, true));
        Assert.Throws<ArgumentException>(() => new SpeechModel(id, new string('n', HeardWords.ModelMaxLength + 1), MadeUpSpeechModels.First.Files, true));
    }
}

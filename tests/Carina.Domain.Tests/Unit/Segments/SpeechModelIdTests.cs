using Carina.Domain.Segments;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelIdTests
{
    [Theory(DisplayName = "an id is read whatever it says, because a row may have been written by a version that knew other models")]
    [InlineData("whisperLargeV3Turbo")]
    [InlineData("a model of a later version")]
    [InlineData("")]
    public void AnIdIsReadWhateverItSays(string written) => Assert.Equal(written, new SpeechModelId(written).Value);

    [Fact(DisplayName = "ids of the same letters are the same id, and letters of another case are another id")]
    public void IdsOfTheSameLettersAreTheSameId()
    {
        Assert.Equal(new SpeechModelId("first"), new SpeechModelId("first"));
        Assert.NotEqual(new SpeechModelId("first"), new SpeechModelId("First"));
    }
}

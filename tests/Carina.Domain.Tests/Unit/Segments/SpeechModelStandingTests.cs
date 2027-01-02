using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelStandingTests
{
    [Theory(DisplayName = "BR-CD-039: only a model that was downloaded and checked can be chosen, whether it is in use or not")]
    [InlineData(SpeechModelState.Missing, false)]
    [InlineData(SpeechModelState.Waiting, false)]
    [InlineData(SpeechModelState.Downloading, false)]
    [InlineData(SpeechModelState.Failed, false)]
    [InlineData(SpeechModelState.Checking, false)]
    [InlineData(SpeechModelState.Ready, true)]
    [InlineData(SpeechModelState.InUse, true)]
    public void OnlyAModelThatIsReadyCanBeChosen(SpeechModelState state, bool can)
        => Assert.Equal(can, new SpeechModelStanding(MadeUpSpeechModels.First, state).CanBeChosen);
}

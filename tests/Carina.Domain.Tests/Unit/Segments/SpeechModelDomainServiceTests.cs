using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelDomainServiceTests
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly SpeechModel First = MadeUpSpeechModels.First;

    private static readonly SpeechModel Second = MadeUpSpeechModels.Second;

    private static readonly SpeechModels Models = new([First, Second]);

    private readonly HeldSegmentSettings settings = new();

    private readonly HeldSpeechModelStandings standings = new();

    private SpeechModelDomainService Service => new(settings, standings);

    [Theory(DisplayName = "BR-CD-039: a model that is not the one chosen can be chosen once it was downloaded and checked, and not before")]
    [InlineData(SpeechModelState.Missing, SpeechModelRefusal.NotReady)]
    [InlineData(SpeechModelState.Waiting, SpeechModelRefusal.NotReady)]
    [InlineData(SpeechModelState.Downloading, SpeechModelRefusal.NotReady)]
    [InlineData(SpeechModelState.Failed, SpeechModelRefusal.NotReady)]
    [InlineData(SpeechModelState.Checking, SpeechModelRefusal.NotReady)]
    [InlineData(SpeechModelState.Ready, null)]
    [InlineData(SpeechModelState.InUse, null)]
    public async Task AModelIsChosenOnlyOnceItIsReady(SpeechModelState state, SpeechModelRefusal? refusal)
    {
        Standing(Second, state);

        Assert.Equal(refusal, await Service.WhyNotChosenAsync(Second, Models, Cancel));
    }

    [Theory(DisplayName = "BR-CD-039: the model already chosen, the standard one while nobody has chosen, can be sent again whether its file is there or not")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheModelAlreadyChosenCanBeSentAgain(bool byAPerson)
    {
        SpeechModel chosen = await ChosenAsync(byAPerson);
        Standing(chosen, SpeechModelState.Missing);

        Assert.Null(await Service.WhyNotChosenAsync(chosen, Models, Cancel));
    }

    [Theory(DisplayName = "BR-CD-039: a model that is in use, is being downloaded or waits is kept, each with its reason, and in any other state one that is not the one chosen can be deleted")]
    [InlineData(SpeechModelState.Missing, null)]
    [InlineData(SpeechModelState.Waiting, SpeechModelRefusal.Waiting)]
    [InlineData(SpeechModelState.Downloading, SpeechModelRefusal.Downloading)]
    [InlineData(SpeechModelState.Failed, null)]
    [InlineData(SpeechModelState.Checking, null)]
    [InlineData(SpeechModelState.Ready, null)]
    [InlineData(SpeechModelState.InUse, SpeechModelRefusal.InUse)]
    public async Task AModelThatIsNeededIsKept(SpeechModelState state, SpeechModelRefusal? refusal)
    {
        Standing(Second, state);

        Assert.Equal(refusal, await Service.WhyNotDeletedAsync(Second, Models, Cancel));
    }

    [Theory(DisplayName = "BR-CD-039: the model chosen, the standard one while nobody has chosen, is kept as the one chosen, whatever else it is")]
    [InlineData(false, SpeechModelState.InUse)]
    [InlineData(true, SpeechModelState.InUse)]
    [InlineData(true, SpeechModelState.Missing)]
    [InlineData(true, SpeechModelState.Downloading)]
    public async Task TheModelChosenIsKept(bool byAPerson, SpeechModelState state)
    {
        SpeechModel chosen = await ChosenAsync(byAPerson);
        Standing(chosen, state);

        Assert.Equal(SpeechModelRefusal.Chosen, await Service.WhyNotDeletedAsync(chosen, Models, Cancel));
    }

    [Fact(DisplayName = "BR-CD-039: how a model stands is asked for by the choice that is kept, so the one just left behind is not taken for the one in use")]
    public async Task HowAModelStandsIsAskedForByTheChoiceKept()
    {
        await ChosenAsync(byAPerson: true);
        Standing(First, SpeechModelState.Ready);

        Assert.Null(await Service.WhyNotDeletedAsync(First, Models, Cancel));
        Assert.Equal(Second, standings.AskedWith);
    }

    private void Standing(SpeechModel model, SpeechModelState state) => standings.Standings = [new SpeechModelStanding(model, state)];

    private async Task<SpeechModel> ChosenAsync(bool byAPerson)
    {
        if (!byAPerson)
        {
            return First;
        }

        await settings.SaveAsync(SegmentSettingsStanding.Unset.Choose(Second.Id, Models)!, Cancel);

        return Second;
    }
}

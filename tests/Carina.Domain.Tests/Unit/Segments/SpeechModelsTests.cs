using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelsTests
{
    private static readonly SpeechModel First = MadeUpSpeechModels.First;

    private static readonly SpeechModel Second = MadeUpSpeechModels.Second;

    private static readonly SpeechModel CannotRun = MadeUpSpeechModels.Of("third", runsHere: false);

    [Fact(DisplayName = "BR-CD-039: while nobody has chosen, the head of the list is the standard one")]
    public void WhileNobodyHasChosenTheHeadOfTheListIsTheStandardOne()
    {
        Assert.Same(First, new SpeechModels([First, Second]).Chosen(null));
        Assert.Same(Second, new SpeechModels([Second, First]).Chosen(null));
    }

    [Fact(DisplayName = "BR-CD-039: the model chosen is the one of that id")]
    public void TheModelChosenIsTheOneOfThatId()
        => Assert.Same(Second, new SpeechModels([First, Second]).Chosen(new SpeechModelId("second")));

    [Theory(DisplayName = "BR-CD-039: an id the list does not hold, or of a model whose program is not on this machine, stands for the standard one")]
    [InlineData("a model of a later version")]
    [InlineData("")]
    [InlineData("third")]
    public void AnIdTheListDoesNotHoldStandsForTheStandardOne(string id)
        => Assert.Same(First, new SpeechModels([First, Second, CannotRun]).Chosen(new SpeechModelId(id)));

    [Fact(DisplayName = "BR-CD-039: a model whose program is not on this machine is neither offered, found, nor the standard one")]
    public void AModelWhoseProgramIsNotHereIsNotOffered()
    {
        SpeechModels models = new([CannotRun, First]);

        Assert.Equal([First], models.Offered);
        Assert.Null(models.Find(CannotRun.Id));
        Assert.Same(First, models.Chosen(null));
    }

    [Fact(DisplayName = "BR-CD-039: with no model this machine can run nothing is offered, and the choice still names the head of the list")]
    public void WithNoModelThisMachineCanRunNothingIsOffered()
    {
        SpeechModels models = new([CannotRun]);

        Assert.Empty(models.Offered);
        Assert.Same(CannotRun, models.Chosen(null));
    }

    [Fact(DisplayName = "BR-CD-039: a list holds at least one model, and no two of one id, one kept name or one file name")]
    public void AListHoldsNoTwoOfOneName()
    {
        Assert.Throws<ArgumentException>(() => new SpeechModels([]));
        Assert.Throws<ArgumentException>(() => new SpeechModels([First, First]));
        Assert.Throws<ArgumentException>(() => new SpeechModels([First, new SpeechModel(Second.Id, First.Name, Second.Files, true)]));
        Assert.Throws<ArgumentException>(() => new SpeechModels([First, new SpeechModel(Second.Id, Second.Name, First.Files, true)]));
    }
}

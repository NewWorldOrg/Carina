using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class SpeechModelInUseTests
{
    private static readonly SpeechModel First = MadeUpSpeechModels.First;

    private static readonly SpeechModel Second = MadeUpSpeechModels.Second;

    private static readonly SpeechModel Third = MadeUpSpeechModels.Of("third");

    [Theory(DisplayName = "BR-CD-039: the model chosen is in use once its files are there and checked, whatever the others are")]
    [InlineData(SpeechModelFiles.Missing)]
    [InlineData(SpeechModelFiles.Unchecked)]
    [InlineData(SpeechModelFiles.Checked)]
    public void TheModelChosenIsInUseOnceItsFilesAreChecked(SpeechModelFiles others)
        => Assert.Equal(new SpeechModelInUse(Second, true), InUse(Second, others, SpeechModelFiles.Checked, others));

    [Theory(DisplayName = "BR-CD-039: while the files of the model chosen are there but not checked yet no model is in use, so nothing moves to another model and back")]
    [InlineData(SpeechModelFiles.Missing)]
    [InlineData(SpeechModelFiles.Unchecked)]
    [InlineData(SpeechModelFiles.Checked)]
    public void WhileTheModelChosenIsNotCheckedNoModelIsInUse(SpeechModelFiles others)
        => Assert.Null(InUse(Second, others, SpeechModelFiles.Unchecked, others));

    [Theory(DisplayName = "BR-CD-039: while the files of the model chosen are missing, another whose files are checked is in use, and says it is not the one chosen")]
    [InlineData(SpeechModelFiles.Checked, SpeechModelFiles.Missing, "first")]
    [InlineData(SpeechModelFiles.Missing, SpeechModelFiles.Checked, "third")]
    [InlineData(SpeechModelFiles.Unchecked, SpeechModelFiles.Checked, "third")]
    [InlineData(SpeechModelFiles.Checked, SpeechModelFiles.Checked, "first")]
    public void WhileTheModelChosenIsMissingAnotherIsInUse(SpeechModelFiles first, SpeechModelFiles third, string inUse)
    {
        SpeechModelInUse? found = InUse(Second, first, SpeechModelFiles.Missing, third);

        Assert.Equal((inUse, false), (found!.Model.Id.Value, found.IsChosen));
    }

    [Theory(DisplayName = "BR-CD-039: while the model chosen is missing and no other is checked, no model is in use")]
    [InlineData(SpeechModelFiles.Missing, SpeechModelFiles.Missing)]
    [InlineData(SpeechModelFiles.Unchecked, SpeechModelFiles.Missing)]
    public void WhileNoModelIsCheckedNoneIsInUse(SpeechModelFiles first, SpeechModelFiles third)
        => Assert.Null(InUse(Second, first, SpeechModelFiles.Missing, third));

    [Fact(DisplayName = "BR-CD-039: a model nothing is known of counts as missing, and one that is not offered is never in use")]
    public void AModelNothingIsKnownOfCountsAsMissing()
    {
        Dictionary<SpeechModelId, SpeechModelFiles> files = new() { [First.Id] = SpeechModelFiles.Checked };

        Assert.Equal(new SpeechModelInUse(First, false), SpeechModelInUse.Of(Second, [First, Second], files));
        Assert.Null(SpeechModelInUse.Of(Second, [Second], files));
    }

    private static SpeechModelInUse? InUse(SpeechModel chosen, SpeechModelFiles first, SpeechModelFiles second, SpeechModelFiles third)
        => SpeechModelInUse.Of(
            chosen,
            [First, Second, Third],
            new Dictionary<SpeechModelId, SpeechModelFiles> { [First.Id] = first, [Second.Id] = second, [Third.Id] = third });
}

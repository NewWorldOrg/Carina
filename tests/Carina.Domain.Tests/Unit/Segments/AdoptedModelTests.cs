using Carina.Domain.Channels;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;

using static Carina.Domain.Tests.Unit.Segments.ThemeModelTests;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class AdoptedModelTests
{
    private static readonly ThemeModel Model = ThemeModelTests.Model(1);

    [Fact(DisplayName = "BR-CD-029: a model is adopted for the opening, the ending or both, told in that order")]
    public void AModelIsAdoptedForItsKinds()
    {
        Assert.Equal([SegmentKind.Ending], new AdoptedModel(Model, [SegmentKind.Ending]).Kinds);
        Assert.Equal([SegmentKind.Opening, SegmentKind.Ending], new AdoptedModel(Model, [SegmentKind.Ending, SegmentKind.Opening]).Kinds);
    }

    [Theory(DisplayName = "BR-CD-029: a model is adopted for at least one kind, for each once, and for no kind it does not answer for")]
    [InlineData(new SegmentKind[0])]
    [InlineData(new[] { SegmentKind.Break })]
    [InlineData(new[] { SegmentKind.Opening, SegmentKind.Programme })]
    [InlineData(new[] { SegmentKind.Opening, SegmentKind.Opening })]
    public void OtherKindsAreRefused(SegmentKind[] kinds) => Assert.Throws<ArgumentException>(() => new AdoptedModel(Model, kinds));

    [Fact(DisplayName = "a model and its kinds are both handed over")]
    public void BothAreHandedOver()
    {
        Assert.Throws<ArgumentNullException>(() => new AdoptedModel(null!, [SegmentKind.Opening]));
        Assert.Throws<ArgumentNullException>(() => new AdoptedModel(Model, null!));
    }

    [Fact(DisplayName = "BR-CD-029: two models answer alike when they are for the same kinds and answer every open question with the same place at chances less than 0.05 apart, or neither answers it")]
    public void ModelsAnswerAlike()
    {
        ThemeQuestion[] open = [Asked(At(60, 130, 2), At(200, 280, 0)), Asked(At(60, 130, -4))];
        AdoptedModel model = Weighing(1);

        Assert.True(model.AnswersLike(Weighing(1.05), open));
        Assert.True(model.AnswersLike(new AdoptedModel(ThemeModelTests.Model(0, (ThemeClue.Level, 1)), [SegmentKind.Opening]), open));
    }

    [Fact(DisplayName = "BR-CD-029: models for other kinds, an answer at another place, chances 0.05 or more apart and an answer only one of them gives are not alike")]
    public void ModelsAnswerOtherwise()
    {
        AdoptedModel model = Weighing(1);

        Assert.False(model.AnswersLike(new AdoptedModel(model.Model, [SegmentKind.Opening, SegmentKind.Ending]), []));
        Assert.False(model.AnswersLike(Weighing(-1), [Asked(At(60, 130, 2), At(200, 280, -2))]));
        Assert.True(model.AnswersLike(Weighing(1.27), [Asked(At(60, 130, 1))]));
        Assert.False(model.AnswersLike(Weighing(1.28), [Asked(At(60, 130, 1))]));
        Assert.False(model.AnswersLike(Weighing(-1), [Asked(At(60, 130, 2))]));
        Assert.False(Weighing(-1).AnswersLike(model, [Asked(At(60, 130, 2))]));
    }

    [Fact(DisplayName = "BR-CD-029: an answer that ends before the sponsors' screen and one that ends after it are shown otherwise, and are not alike")]
    public void AnAnswerWithTheSponsorsIsNotAlike()
    {
        ThemeCandidate without = At(60, 149, 3);
        ThemeQuestion asked = Asked(At(60, 158.3, -3), without with { Place = without.Place with { SlotEnds = TimeSpan.FromSeconds(159) } });

        Assert.True(Weighing(1).AnswersLike(Weighing(1), [asked]));
        Assert.False(Weighing(1).AnswersLike(Weighing(-1), [asked]));
    }

    [Fact(DisplayName = "BR-CD-029: questions the rules or the captions decided, and those of a kind the models are not for, are not asked of them")]
    public void OnlyOpenQuestionsAreAsked()
    {
        ThemeQuestion open = Asked(At(60, 130, 2));

        Assert.True(Weighing(1).AnswersLike(Weighing(-1), [open with { Decided = open.Candidates[0].Place }, open with { IsDecidedByCaptions = true }, open with { Kind = SegmentKind.Ending }]));
        Assert.Throws<ArgumentNullException>(() => Weighing(1).AnswersLike(null!, []));
        Assert.Throws<ArgumentNullException>(() => Weighing(1).AnswersLike(Weighing(1), null!));
    }

    private static AdoptedModel Weighing(double level) => new(ThemeModelTests.Model(0, (ThemeClue.Level, level)), [SegmentKind.Opening]);

    private static ThemeQuestion Asked(params ThemeCandidate[] candidates)
        => new(new SeriesMember(RecordingId.New(), new NetworkId(1), new ServiceId(1), "架空の物語", new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc)), SegmentKind.Opening, candidates);
}

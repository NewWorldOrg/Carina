using Carina.Infrastructure.Recordings;

namespace Carina.Infrastructure.Tests.Unit.Infra.Recordings;

[Trait("Category", "Unit")]
public sealed class TroublesAlreadyToldTests
{
    private const string Trouble = "a stream that broke";

    [Fact]
    public void ATroubleIsNewsTheFirstTimeAndNotWhileItStandsTheSameWay()
    {
        TroublesAlreadyTold told = new();
        Guid subject = Guid.NewGuid();

        Assert.True(told.IsNews(Trouble, subject, "refused"));
        Assert.False(told.IsNews(Trouble, subject, "refused"));
    }

    [Fact]
    public void ATroubleThatStandsADifferentWayIsNewsAgain()
    {
        TroublesAlreadyTold told = new();
        Guid subject = Guid.NewGuid();

        told.IsNews(Trouble, subject, "refused");

        Assert.True(told.IsNews(Trouble, subject, "unreachable"));
    }

    [Fact]
    public void OneSubjectsTroubleSaysNothingOfAnothers()
    {
        TroublesAlreadyTold told = new();

        told.IsNews(Trouble, Guid.NewGuid(), "refused");

        Assert.True(told.IsNews(Trouble, Guid.NewGuid(), "refused"));
    }

    [Fact]
    public void ATroubleThatClearedSaysWhetherItWasStandingAndIsNewsTheNextTime()
    {
        TroublesAlreadyTold told = new();
        Guid subject = Guid.NewGuid();

        told.IsNews(Trouble, subject, "refused");

        Assert.True(told.Cleared(Trouble, subject));
        Assert.False(told.Cleared(Trouble, subject));
        Assert.True(told.IsNews(Trouble, subject, "refused"));
    }

    [Fact]
    public void KeepingOnlySomeSubjectsForgetsTheOthersOfThatTroubleAndLeavesOtherTroublesAlone()
    {
        TroublesAlreadyTold told = new();
        Guid kept = Guid.NewGuid();
        Guid gone = Guid.NewGuid();

        told.IsNews(Trouble, kept, "refused");
        told.IsNews(Trouble, gone, "refused");
        told.IsNews("something else", gone, "refused");

        told.KeepOnly(Trouble, new HashSet<Guid> { kept });

        Assert.False(told.IsNews(Trouble, kept, "refused"));
        Assert.True(told.IsNews(Trouble, gone, "refused"));
        Assert.False(told.IsNews("something else", gone, "refused"));
    }
}

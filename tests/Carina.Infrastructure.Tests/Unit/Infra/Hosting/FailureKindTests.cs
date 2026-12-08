using Carina.Infrastructure.Hosting;

namespace Carina.Infrastructure.Tests.Unit.Infra.Hosting;

[Trait("Category", "Unit")]
public sealed class FailureKindTests
{
    [Fact(DisplayName = "two failures of the same types, one inside the other, are of one kind whatever they say")]
    public void TheSameChainOfTypesIsOneKindWhateverItSays()
    {
        InvalidOperationException first = new("the first try", new IOException("refused"));
        InvalidOperationException second = new("the second try", new IOException("refused again, with other words"));

        Assert.Equal(FailureKind.Of(first), FailureKind.Of(second));
    }

    [Fact(DisplayName = "a failure with another type inside it is of another kind, and so is one with nothing inside it")]
    public void AnotherTypeAnywhereInTheChainIsAnotherKind()
    {
        string wrappedIo = FailureKind.Of(new InvalidOperationException("made up", new IOException("made up")));
        string wrappedTimeout = FailureKind.Of(new InvalidOperationException("made up", new TimeoutException("made up")));
        string bare = FailureKind.Of(new InvalidOperationException("made up"));

        Assert.Equal(3, new[] { wrappedIo, wrappedTimeout, bare }.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact(DisplayName = "the kind names every type from the outside in, so that the line can be searched for by it")]
    public void TheKindNamesEveryTypeFromTheOutsideIn()
        => Assert.Equal(
            "System.InvalidOperationException > System.IO.IOException",
            FailureKind.Of(new InvalidOperationException("made up", new IOException("made up"))));

    [Fact(DisplayName = "a chain deeper than is followed is cut, so that a kind is never longer than that")]
    public void AChainDeeperThanIsFollowedIsCut()
    {
        Exception deep = new IOException("the innermost");

        for (int wrapped = 0; wrapped < FailureKind.DeepestFollowed * 2; wrapped++)
        {
            deep = new InvalidOperationException("made up", deep);
        }

        Assert.Equal(FailureKind.DeepestFollowed, FailureKind.Of(deep).Split(" > ").Length);
    }
}

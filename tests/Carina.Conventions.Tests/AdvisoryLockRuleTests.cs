namespace Carina.Conventions.Tests;

public sealed class AdvisoryLockRuleTests
{
    [Fact]
    public void EachLockOfTheDatabaseHasANumberOfItsOwn()
    {
        Assert.NotEmpty(AdvisoryLockRules.Numbers(RepositoryPaths.SourceDirectory));
        Assert.Empty(AdvisoryLockRules.NumbersTakenTwice(RepositoryPaths.SourceDirectory));
    }
}

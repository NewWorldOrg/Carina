using System.Reflection;

using Carina.Domain.Base;
using Carina.Domain.Encodings;
using Carina.Infrastructure.Persistence;

namespace Carina.Conventions.Tests;

public sealed class EncodeRetirementRuleTests
{
    private static readonly IReadOnlyList<Assembly> Production =
    [
        typeof(Program).Assembly,
        typeof(CarinaDbContext).Assembly,
        typeof(CommonValueObject<>).Assembly,
    ];

    [Fact(DisplayName = "BR-ED2-015: nothing takes a profile out of the ledger, because a profile that no longer stands is retired")]
    public void NothingTakesAProfileOutOfTheLedger()
    {
        Assert.Empty(
            CallSiteCensus.CallersOf(Production, typeof(IEncodeProfileRepository), nameof(IEncodeProfileRepository.RemoveAsync)));
    }

    [Fact(DisplayName = "BR-ED2-015: nothing takes a destination out of the ledger, because a destination that no longer stands is retired")]
    public void NothingTakesADestinationOutOfTheLedger()
    {
        Assert.Empty(
            CallSiteCensus.CallersOf(
                Production,
                typeof(IEncodeDestinationRepository),
                nameof(IEncodeDestinationRepository.RemoveAsync)));
    }

    [Fact(DisplayName = "the job ledger has no way in that takes a row out of it")]
    public void TheJobLedgerHasNoWayInThatTakesARowOutOfIt()
    {
        Assert.DoesNotContain(
            typeof(IEncodeJobRepository).GetMethods(),
            method => method.Name.Contains("Remove", StringComparison.Ordinal)
                || method.Name.Contains("Delete", StringComparison.Ordinal)
                || method.Name.Contains("Discard", StringComparison.Ordinal));
    }
}

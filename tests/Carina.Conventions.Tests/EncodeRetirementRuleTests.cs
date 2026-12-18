using System.Reflection;

using Carina.Domain.Encodings;

namespace Carina.Conventions.Tests;

public sealed class EncodeRetirementRuleTests
{
    [Theory(DisplayName = "BR-ED2-015: the ledger has no way in that takes a profile or a destination out of it, because one that no longer stands is retired")]
    [InlineData(typeof(IEncodeProfileRepository))]
    [InlineData(typeof(IEncodeDestinationRepository))]
    public void TheLedgerHasNoWayInThatTakesARowOutOfIt(Type ledger)
    {
        Assert.DoesNotContain(
            ledger.GetMethods(),
            method => method.Name.Contains("Remove", StringComparison.Ordinal)
                || method.Name.Contains("Delete", StringComparison.Ordinal)
                || method.Name.Contains("Discard", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "BR-ED2-015: a profile or a destination, once written, is changed in one way only: it is retired")]
    [InlineData(typeof(EncodeProfile))]
    [InlineData(typeof(EncodeDestination))]
    public void ARowOnceWrittenIsOnlyEverRetired(Type row)
    {
        MethodInfo[] changing =
        [
            .. row.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.ReturnType == typeof(void)),
        ];

        Assert.Equal([nameof(EncodeProfile.Retire)], changing.Select(method => method.Name));
    }

    [Fact(DisplayName = "the job ledger has no way of asking what still holds a profile or a destination, since neither is ever taken away")]
    public void TheJobLedgerDoesNotSayWhatHoldsAProfileOrADestination()
    {
        Assert.DoesNotContain(
            typeof(IEncodeJobRepository).GetMethods(),
            method => method.Name.StartsWith("HoldOn", StringComparison.Ordinal));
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

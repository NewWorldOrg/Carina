namespace Carina.Conventions.Tests;

public sealed class MigrationModelConventionRuleTests
{
    private static readonly string Migrations = Path.Combine(RepositoryPaths.SourceDirectory, "Carina.Db", "Migrations");

    [Fact(DisplayName = "an older migration whose SQL does not read the model has an empty Designer class, so that the whole model is not compiled once a migration")]
    public void AnOlderMigrationKeepsNoModelNothingReads()
        => Assert.Empty(MigrationModelConventionRules.ModelsNothingReads(Migrations));

    [Fact(DisplayName = "the newest two migrations, and one whose own SQL or the next one's reads the model, keep what the generator wrote")]
    public void AMigrationWhoseModelIsReadKeepsIt()
        => Assert.Empty(MigrationModelConventionRules.ModelsThatAreMissing(Migrations));

    [Fact(DisplayName = "a column a migration adds says its type, because without it EF takes the type from the model that is emptied later")]
    public void AColumnSaysItsType()
        => Assert.Empty(MigrationModelConventionRules.ColumnsWithoutAType(Migrations));
}

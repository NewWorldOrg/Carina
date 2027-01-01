namespace Carina.Conventions.Tests;

public sealed class MigrationModelConventionRuleSelfCheckTests : IDisposable
{
    private const string AddsAColumn = "migrationBuilder.AddColumn<int>(name: \"b\", table: \"a\");";

    private readonly string directory = Directory.CreateTempSubdirectory("carina-migration-models-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    public static TheoryData<string> EveryOperationThatReadsTheModel => [.. MigrationModelConventionRules.OperationsThatReadTheModel];

    [Fact]
    public void AnOlderModelNothingReadsIsFoundAndTheNewestTwoAreNot()
    {
        Write("1_First", AddsAColumn, model: true);
        Write("2_Second", AddsAColumn, model: true);
        Write("3_Third", AddsAColumn, model: true);

        Assert.Equal(["1_First"], MigrationModelConventionRules.ModelsNothingReads(directory));
        Assert.Empty(MigrationModelConventionRules.ModelsThatAreMissing(directory));
    }

    [Theory]
    [MemberData(nameof(EveryOperationThatReadsTheModel))]
    public void TheModelOfAMigrationThatReadsItAndOfTheOneBeforeAreNeeded(string operation)
    {
        Write("1_First", AddsAColumn, model: false);
        Write("2_Second", AddsAColumn, model: false);
        Write("3_Third", $"migrationBuilder{operation}", model: false);
        Write("4_Fourth", AddsAColumn, model: true);
        Write("5_Fifth", AddsAColumn, model: true);

        Assert.Equal(["2_Second", "3_Third"], MigrationModelConventionRules.ModelsThatAreMissing(directory));
        Assert.Empty(MigrationModelConventionRules.ModelsNothingReads(directory));
    }

    [Fact]
    public void AnEmptiedNewestMigrationIsFound()
    {
        Write("1_First", AddsAColumn, model: false);
        Write("2_Second", AddsAColumn, model: false);
        Write("3_Third", AddsAColumn, model: true);

        Assert.Equal(["2_Second"], MigrationModelConventionRules.ModelsThatAreMissing(directory));
    }

    [Fact]
    public void AColumnThatDoesNotSayItsTypeIsFoundHoweverItIsAdded()
    {
        File.WriteAllText(
            Path.Combine(directory, "1_First.cs"),
            """
            class First
            {
                void Up(MigrationBuilder migrationBuilder)
                {
                    migrationBuilder.AddColumn<string>(name: "b", table: "a");
                    migrationBuilder.AddColumn<string>(name: "c", table: "a", type: "jsonb");
                    migrationBuilder.CreateTable(name: "d", columns: table => new
                    {
                        e = table.Column<string>(nullable: false),
                        f = table.Column<string>(type: "jsonb", nullable: false),
                    });
                }
            }
            """);

        Assert.Equal(["1_First.cs:5", "1_First.cs:9"], MigrationModelConventionRules.ColumnsWithoutAType(directory));
    }

    private void Write(string name, string up, bool model)
    {
        File.WriteAllText(Path.Combine(directory, $"{name}.cs"), up);
        File.WriteAllText(
            Path.Combine(directory, $"{name}.Designer.cs"),
            model ? "protected override void BuildTargetModel(ModelBuilder modelBuilder) { }" : "partial class Empty { }");
    }
}

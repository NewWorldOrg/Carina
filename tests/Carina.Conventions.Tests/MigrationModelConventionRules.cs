using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Carina.Conventions.Tests;

public static class MigrationModelConventionRules
{
    public const int TheNewestThatKeepTheirModel = 2;

    private const string TheModel = "BuildTargetModel";

    private const string Designer = ".Designer.cs";

    public static readonly IReadOnlyList<string> OperationsThatReadTheModel =
    [
        ".AlterColumn",
        ".InsertData",
        ".UpdateData",
        ".DeleteData",
        "Npgsql:TsVectorConfig",
    ];

    public static IReadOnlyList<string> ModelsNothingReads(string directory)
        => [.. Migrations(directory).Where(migration => migration is { HasModel: true, NeedsModel: false }).Select(migration => migration.Name)];

    public static IReadOnlyList<string> ModelsThatAreMissing(string directory)
        => [.. Migrations(directory).Where(migration => migration is { HasModel: false, NeedsModel: true }).Select(migration => migration.Name)];

    public static IReadOnlyList<string> ColumnsWithoutAType(string directory)
        =>
        [
            .. Directory.GetFiles(directory, "*.cs")
                .Where(file => !file.EndsWith(Designer, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(call => AddsAColumn(call) && !SaysItsType(call))
                    .Select(call => $"{Path.GetFileName(file)}:{call.GetLocation().GetLineSpan().StartLinePosition.Line + 1}")),
        ];

    private static bool AddsAColumn(InvocationExpressionSyntax call)
        => call.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.ValueText: "AddColumn" or "Column" } };

    private static bool SaysItsType(InvocationExpressionSyntax call)
        => call.ArgumentList.Arguments.Any(argument => argument.NameColon?.Name.Identifier.ValueText is "type");

    private static IReadOnlyList<Migration> Migrations(string directory)
    {
        string[] designers = [.. Directory.GetFiles(directory, $"*{Designer}").Order(StringComparer.Ordinal)];
        bool[] reads = [.. designers.Select(ReadsTheModel)];

        return
        [
            .. designers.Select((designer, at) => new Migration(
                Path.GetFileName(designer)[..^Designer.Length],
                File.ReadAllText(designer).Contains(TheModel, StringComparison.Ordinal),
                at >= designers.Length - TheNewestThatKeepTheirModel || reads[at] || reads[at + 1])),
        ];
    }

    private static bool ReadsTheModel(string designer)
    {
        string migration = File.ReadAllText($"{designer[..^Designer.Length]}.cs");

        return OperationsThatReadTheModel.Any(operation => migration.Contains(operation, StringComparison.Ordinal));
    }

    private readonly record struct Migration(string Name, bool HasModel, bool NeedsModel);
}

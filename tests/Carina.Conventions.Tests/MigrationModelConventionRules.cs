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
    ];

    public static IReadOnlyList<string> ModelsNothingReads(string directory)
        => [.. Migrations(directory).Where(migration => migration is { HasModel: true, NeedsModel: false }).Select(migration => migration.Name)];

    public static IReadOnlyList<string> ModelsThatAreMissing(string directory)
        => [.. Migrations(directory).Where(migration => migration is { HasModel: false, NeedsModel: true }).Select(migration => migration.Name)];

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

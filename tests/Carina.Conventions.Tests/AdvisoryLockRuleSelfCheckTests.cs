namespace Carina.Conventions.Tests;

public sealed class AdvisoryLockRuleSelfCheckTests
{
    private const string InAFile = "Carina.Infrastructure/Widgets/Widget.cs";

    private const string InAnother = "Carina.Infrastructure/Gadgets/Gadget.cs";

    private const string InAMigration = "Carina.Db/Migrations/20260101000000_Widgets.cs";

    private const string InALaterMigration = "Carina.Db/Migrations/20260201000000_Gadgets.cs";

    [Theory]
    [InlineData("5_243_197_610_901", "5_243_197_610_901", true)]
    [InlineData("5_243_197_610_901", "5243197610901", true)]
    [InlineData("5_243_197_610_901", "5_243_197_610_901L", true)]
    [InlineData("5_243_197_610_901l", "5_243_197_610_901UL", true)]
    [InlineData("5_243_197_610_901", "5243197610901L", true)]
    [InlineData("5_243_197_610_901", "5_243_197_610_902", false)]
    [InlineData("5_243_197_610_901", "5_243_197_610_9010", false)]
    [InlineData("5_243_197_610_901", "5_243_197_610_901_0", false)]
    public void ANumberTwoFilesTakeIsReported(string one, string other, bool reported)
    {
        using SourceTree tree = new();
        tree.Write(InAFile, $"class Widget {{ const long Lock = {one}; }}");
        tree.Write(InAnother, $"class Gadget {{ const string Lock = \"SELECT pg_advisory_xact_lock({other})\"; }}");

        Assert.Equal(reported ? [$"5243197610901: {InAnother}, {InAFile}"] : [], AdvisoryLockRules.NumbersTakenTwice(tree.Root));
    }

    [Fact]
    public void ANumberTwoLocksOfOneFileTakeIsReported()
    {
        using SourceTree tree = new();
        tree.Write(InAFile, "class Widget { const long Lock = 5_243_197_610_901; const long Another = 5_243_197_610_901; }");

        Assert.Equal([$"5243197610901: {InAFile}, {InAFile}"], AdvisoryLockRules.NumbersTakenTwice(tree.Root));
    }

    [Fact]
    public void ANumberMigrationsShareIsTheirOwnUnlessTheApplicationTakesItToo()
    {
        using SourceTree tree = new();
        tree.Write(InAMigration, "class Widgets { const string Turn = \"SELECT pg_advisory_xact_lock(5243197610901)\"; }");
        tree.Write(InALaterMigration, "class Gadgets { const string Turn = \"SELECT pg_advisory_xact_lock(5243197610901)\"; }");

        Assert.Empty(AdvisoryLockRules.NumbersTakenTwice(tree.Root));

        tree.Write(InAFile, "class Widget { const long Lock = 5_243_197_610_901; }");

        Assert.Equal([$"5243197610901: {InAFile}, {AdvisoryLockRules.Migrations}"], AdvisoryLockRules.NumbersTakenTwice(tree.Root));
    }

    [Fact]
    public void AMigrationTakesALockOfTheApplicationByItsName()
    {
        using SourceTree tree = new();
        tree.Write(InAFile, "class Widget { public const long Lock = 5_243_197_610_901; }");
        tree.Write(InAMigration, "class Widgets { static readonly string Turn = $\"SELECT pg_advisory_xact_lock({Widget.Lock})\"; }");

        Assert.Empty(AdvisoryLockRules.NumbersTakenTwice(tree.Root));
    }

    [Fact]
    public void ABuildsOutputIsLeftAlone()
    {
        using SourceTree tree = new();
        tree.Write(InAFile, "class Widget { const long Lock = 5_243_197_610_901; }");
        tree.Write("Carina.Infrastructure/obj/Widget.cs", "class Widget { const long Lock = 5_243_197_610_901; }");

        Assert.Empty(AdvisoryLockRules.NumbersTakenTwice(tree.Root));
    }

    private sealed class SourceTree : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("carina-advisory-lock-rules-");

        public string Root => directory.FullName;

        public void Write(string path, string source)
        {
            string full = Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, source);
        }

        public void Dispose() => directory.Delete(recursive: true);
    }
}

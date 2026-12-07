namespace Carina.Db;

public sealed class MigrationProgress(TextWriter output)
{
    public const string NothingToApply = "Nothing to apply.";

    private const string None = "none";

    private readonly List<string> begun = [];

    private IReadOnlyList<string> pending = [];

    public string Finished => begun.Count is 0 ? NothingToApply : $"{begun.Count} migration(s) applied.";

    public string WhereItStopped
        => begun.Count is 0
            ? string.Empty
            : $" while applying {begun[^1]} (ran before it in this run: {Named(begun.SkipLast(1))}; "
              + $"not reached: {Named(pending.Except(begun, StringComparer.Ordinal))})";

    public void Expect(IReadOnlyList<string> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);

        this.pending = pending;
    }

    public void Applying(string migration)
    {
        begun.Add(migration);
        output.WriteLine($"Applying migration {migration}.");
    }

    private static string Named(IEnumerable<string> migrations)
    {
        string named = string.Join(", ", migrations);

        return named.Length is 0 ? None : named;
    }
}

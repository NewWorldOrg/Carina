namespace Carina.Domain.Logs;

public sealed record LogRedactionTargets(IReadOnlyList<string> Hosts, IReadOnlyList<string> Places);

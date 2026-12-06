namespace Carina.Domain.Logs;

public sealed record LogLinePage(IReadOnlyList<LabelledLogLine> Lines, bool More);

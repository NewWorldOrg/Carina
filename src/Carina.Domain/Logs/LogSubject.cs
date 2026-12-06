namespace Carina.Domain.Logs;

public sealed record LogSubject
{
    public LogSubject(LogSubjectKind kind, string id)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A line names a recording, an encode job or a reservation.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        Kind = kind;
        Id = id;
    }

    public LogSubjectKind Kind { get; }

    public string Id { get; }
}

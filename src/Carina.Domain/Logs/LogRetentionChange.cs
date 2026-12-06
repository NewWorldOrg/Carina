namespace Carina.Domain.Logs;

public sealed record LogRetentionChange(LogSettings? Settings, int Forgotten)
{
    public static LogRetentionChange Refused { get; } = new(null, 0);

    public bool IsRefused => Settings is null;
}

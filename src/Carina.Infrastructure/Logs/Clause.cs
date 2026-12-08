namespace Carina.Infrastructure.Logs;

public static class Clause
{
    public static string WithoutFullStop(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        string trimmed = text.TrimEnd();

        return trimmed.EndsWith('.') && !trimmed.EndsWith("..", StringComparison.Ordinal) ? trimmed[..^1] : trimmed;
    }
}

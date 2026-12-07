namespace Carina.Infrastructure.Streaming;

public static class KeptErrorLines
{
    public static string OnOneLine(string? kept)
        => string.Join(
            " | ",
            (kept ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

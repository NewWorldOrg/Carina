using Carina.Domain.Base;

namespace Carina.Domain.Recordings;

public sealed class OutputRoot : CommonValueObject<string>
{
    public const int MaxLength = 64;

    public OutputRoot(string value)
        : base(Validated(value))
    {
    }

    public static bool IsUsable(string? value) => !string.IsNullOrWhiteSpace(value) && Refusal(value) is null;

    private static string Validated(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        if (Refusal(value) is { } refusal)
        {
            throw new ArgumentException(refusal, nameof(value));
        }

        return value;
    }

    private static string? Refusal(string value)
    {
        if (value.Length > MaxLength)
        {
            return $"An output root is at most {MaxLength} characters, but this one has {value.Length}.";
        }

        foreach (char letter in value)
        {
            bool allowed = letter is >= 'a' and <= 'z'
                or >= 'A' and <= 'Z'
                or >= '0' and <= '9'
                or '-'
                or '_'
                or '.';

            if (!allowed)
            {
                return $"An output root is a name the driver declared, not a path, so '{letter}' has no place in one.";
            }
        }

        return value.Contains("..", StringComparison.Ordinal)
            ? "An output root names a room, never the way out of one."
            : null;
    }
}

using Carina.Domain.Base;

namespace Carina.Domain.Streaming;

public sealed class LiveWireId : CommonValueObject<string>
{
    public const int Digits = 32;

    public LiveWireId(string value)
        : base(Validated(value))
    {
    }

    public static LiveWireId? Read(string? said)
        => said is not null && IsShaped(said) ? new LiveWireId(said) : null;

    private static string Validated(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!IsShaped(value))
        {
            throw new ArgumentException(
                $"A wire is named by {Digits} lower-case hexadecimal digits.",
                nameof(value));
        }

        return value;
    }

    private static bool IsShaped(string said)
        => said.Length is Digits && said.All(char.IsAsciiHexDigitLower);
}

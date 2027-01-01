using Carina.Domain.Base;

namespace Carina.Domain.Recordings;

public sealed class DiskFolder : CommonValueObject<string>
{
    public const int MaxLength = 255;

    public const string RoomOfRecordings = "carina";

    public const string Mark = ".carina-disk";

    public DiskFolder(string value)
        : base(Validated(value))
    {
    }

    public static bool IsUsable(string? value) => value is not null && Refusal(value) is null;

    public string RoomUnder(string disksFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(disksFolder);

        return Path.Combine(disksFolder, Value, RoomOfRecordings);
    }

    private static string Validated(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (Refusal(value) is { } refusal)
        {
            throw new ArgumentException(refusal, nameof(value));
        }

        return value;
    }

    private static string? Refusal(string value)
    {
        if (value.Length is 0 or > MaxLength)
        {
            return $"The folder of a disk is a name of 1 to {MaxLength} characters, but this one has {value.Length}.";
        }

        if (value is "." or "..")
        {
            return "The folder of a disk is one entry of the folder the disks are under, never that folder or the one above it.";
        }

        if (value.Contains('/', StringComparison.Ordinal) || value.Contains('\0', StringComparison.Ordinal))
        {
            return "The folder of a disk is one entry of the folder the disks are under, not a path through it.";
        }

        return null;
    }
}

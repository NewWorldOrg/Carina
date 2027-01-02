namespace Carina.Domain.Recordings;

public enum SecondLookStanding
{
    NotAsked,
    Unanswered,
    Unseen,
    Seen,
}

public sealed record OutputRootSecondLook
{
    public static readonly OutputRootSecondLook Unanswered = new(SecondLookStanding.Unanswered, null);

    public static readonly OutputRootSecondLook Unseen = new(SecondLookStanding.Unseen, null);

    private OutputRootSecondLook(SecondLookStanding standing, string? path)
    {
        Standing = standing;
        Path = path;
    }

    public SecondLookStanding Standing { get; }

    public string? Path { get; }

    public static OutputRootSecondLook NotAsked(string? path) => new(SecondLookStanding.NotAsked, path);

    public static OutputRootSecondLook Seen(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return new OutputRootSecondLook(SecondLookStanding.Seen, path);
    }
}

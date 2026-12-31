namespace Carina.Domain.Recordings;

public sealed record FileWeighing
{
    public static readonly FileWeighing Unanswered = new(null, true);

    private FileWeighing(long? bytes, bool isUnanswered)
    {
        Bytes = bytes;
        IsUnanswered = isUnanswered;
    }

    public long? Bytes { get; }

    public bool IsUnanswered { get; }

    public static FileWeighing Of(long? bytes)
        => bytes is < 0
            ? throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "A file holds no fewer than no bytes.")
            : new FileWeighing(bytes, false);
}

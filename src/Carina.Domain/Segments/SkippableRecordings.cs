namespace Carina.Domain.Segments;

public sealed record SkippableRecordings(int Recordings, int Breaks, SkippableThemes Openings, SkippableThemes Endings)
{
    public static SkippableRecordings None { get; } = new(0, 0, new SkippableThemes(0, 0), new SkippableThemes(0, 0));
}

public sealed record SkippableThemes(int Recordings, int ByLearning);

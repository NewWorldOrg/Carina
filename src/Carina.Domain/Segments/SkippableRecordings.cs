namespace Carina.Domain.Segments;

public sealed record SkippableRecordings(int Recordings, int Breaks, SkippableAnime Anime)
{
    public static SkippableRecordings None { get; } = new(0, 0, new SkippableAnime(0, new SkippableThemes(0, 0), new SkippableThemes(0, 0)));
}

public sealed record SkippableAnime(int Recordings, SkippableThemes Openings, SkippableThemes Endings);

public sealed record SkippableThemes(int Recordings, int ByLearning);

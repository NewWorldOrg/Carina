using Carina.Api.Services;
using Carina.Domain.Segments;

namespace Carina.Api.Responder.Segments;

public sealed record SkippableThemeResponder(int Recordings, int ByLearning)
{
    public static SkippableThemeResponder Of(SkippableThemes themes)
    {
        ArgumentNullException.ThrowIfNull(themes);

        return new SkippableThemeResponder(themes.Recordings, themes.ByLearning);
    }
}

public sealed record SkippableAnimeResponder(int Recordings, SkippableThemeResponder Opening, SkippableThemeResponder Ending)
{
    public static SkippableAnimeResponder Of(SkippableAnime anime)
    {
        ArgumentNullException.ThrowIfNull(anime);

        return new SkippableAnimeResponder(anime.Recordings, SkippableThemeResponder.Of(anime.Openings), SkippableThemeResponder.Of(anime.Endings));
    }
}

public sealed record SkippableResponder(int Recordings, int Cm, SkippableAnimeResponder Anime)
{
    public static SkippableResponder Of(SkippableRecordings skippable)
    {
        ArgumentNullException.ThrowIfNull(skippable);

        return new SkippableResponder(skippable.Recordings, skippable.Breaks, SkippableAnimeResponder.Of(skippable.Anime));
    }
}

public sealed record LearnedThemeResponder(LearnedUse Use, double Progress)
{
    public static LearnedThemeResponder Of(ThemeStanding standing)
    {
        ArgumentNullException.ThrowIfNull(standing);

        return new LearnedThemeResponder(standing.Use, standing.Progress);
    }
}

public sealed record ThemeLearningResponder(LearnedThemeResponder Opening, LearnedThemeResponder Ending);

public sealed record SkipThresholdResponder(double Current);

public sealed record SegmentStatusResponder(SkippableResponder Skippable, ThemeLearningResponder Learning, SkipThresholdResponder SkipThreshold)
{
    public static SegmentStatusResponder Of(SegmentStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return new SegmentStatusResponder(
            SkippableResponder.Of(status.Skippable),
            new ThemeLearningResponder(LearnedThemeResponder.Of(status.Opening), LearnedThemeResponder.Of(status.Ending)),
            new SkipThresholdResponder(status.Settings.SkipThreshold));
    }
}

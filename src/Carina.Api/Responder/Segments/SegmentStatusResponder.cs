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

public sealed record SkippableResponder(int Recordings, int Cm, SkippableThemeResponder Opening, SkippableThemeResponder Ending)
{
    public static SkippableResponder Of(SkippableRecordings skippable)
    {
        ArgumentNullException.ThrowIfNull(skippable);

        return new SkippableResponder(skippable.Recordings, skippable.Breaks, SkippableThemeResponder.Of(skippable.Openings), SkippableThemeResponder.Of(skippable.Endings));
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

public sealed record SpeechModelResponder(
    string Id,
    long Bytes,
    SpeechModelState State,
    long? Received,
    SpeechModelFailure? Failure,
    long? Short)
{
    public static SpeechModelResponder Of(SpeechModelStanding standing)
    {
        ArgumentNullException.ThrowIfNull(standing);

        return new SpeechModelResponder(
            standing.Model.Id.Value,
            standing.Model.Bytes,
            standing.State,
            standing.Received,
            standing.Setback?.Failure,
            standing.Setback?.Short);
    }
}

public sealed record SpeechModelRefusedResponder(SpeechModelRefusal Refusal)
{
    public static SpeechModelRefusedResponder Of(SpeechModelRefusal refusal) => new(refusal);
}

public sealed record SpeechResponder(string Chosen, IReadOnlyList<SpeechModelResponder> Models, int Recordings, int Heard)
{
    public static SpeechResponder Of(SpeechStatus speech)
    {
        ArgumentNullException.ThrowIfNull(speech);

        return new SpeechResponder(speech.Chosen.Id.Value, [.. speech.Models.Select(SpeechModelResponder.Of)], speech.Counts.Recordings, speech.Counts.Heard);
    }
}

public sealed record SegmentStatusResponder(
    SkippableResponder Skippable,
    ThemeLearningResponder Learning,
    SkipThresholdResponder SkipThreshold,
    SpeechResponder Speech)
{
    public static SegmentStatusResponder Of(SegmentStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return new SegmentStatusResponder(
            SkippableResponder.Of(status.Skippable),
            new ThemeLearningResponder(LearnedThemeResponder.Of(status.Opening), LearnedThemeResponder.Of(status.Ending)),
            new SkipThresholdResponder(status.Settings.SkipThreshold),
            SpeechResponder.Of(status.Speech));
    }
}

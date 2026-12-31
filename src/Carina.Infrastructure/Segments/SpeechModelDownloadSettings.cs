using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record SpeechModelDownloadSettings
{
    public static readonly SpeechModelDownloadSettings Default = new();

    public TimeSpan BeforeFirstLook { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan BetweenLooks { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan LongestSilence { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan BeforeAnotherTry { get; init; } = TimeSpan.FromHours(1);

    public TimeSpan BeforeAnotherTryWhenDamaged { get; init; } = TimeSpan.FromDays(1);

    public long SpaceToSpare { get; init; } = 256L * 1024 * 1024;

    public TimeSpan After(SpeechModelFailure failure) => failure is SpeechModelFailure.Damaged ? BeforeAnotherTryWhenDamaged : BeforeAnotherTry;
}

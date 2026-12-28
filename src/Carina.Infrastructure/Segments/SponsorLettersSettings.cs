namespace Carina.Infrastructure.Segments;

public sealed record SponsorLettersSettings
{
    public static readonly SponsorLettersSettings Default = new();

    public TimeSpan BeforeFirstLook { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan BetweenLooks { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan AfterARecording { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan WhileReading { get; init; } = TimeSpan.FromSeconds(3);

    public TimeSpan LongestTaking { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan LongestReading { get; init; } = TimeSpan.FromMinutes(5);

    public int AtMostALook { get; init; } = 50;
}

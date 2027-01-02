using Carina.Domain.Segments;

namespace Carina.Infrastructure.Segments;

public sealed record WordsHearingSettings
{
    public const string InTheImage = "/opt/whisper/whisper-cli";

    public const string ModelsBesideTheImage = "/var/lib/carina/models";

    public const int MostThreads = 4;

    public static readonly WordsHearingSettings Default = new();

    public string Programme { get; init; } = InTheImage;

    public string Models { get; init; } = ModelsBesideTheImage;

    public int Threads { get; init; } = ThreadsOn(Environment.ProcessorCount);

    public TimeSpan BeforeFirstLook { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan BetweenLooks { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan AfterARecording { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan WhileHearing { get; init; } = TimeSpan.FromSeconds(3);

    public TimeSpan LongestCut { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan LongestHearing { get; init; } = TimeSpan.FromMinutes(20);

    public int AtMostALook { get; init; } = 50;

    public static int ThreadsOn(int processors) => Math.Clamp(processors / 2, 1, MostThreads);

    public string PathOf(SpeechModelFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return Path.Combine(Models, file.Name);
    }
}

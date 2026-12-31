namespace Carina.Infrastructure.Segments;

public sealed record WordsHearingSettings
{
    public const string InTheImage = "/opt/whisper/whisper-cli";

    public const string ModelInTheImage = "/opt/whisper/ggml-large-v3-turbo-q5_0.bin";

    public const string ModelsBesideTheImage = "/var/lib/carina/models";

    public const int MostThreads = 4;

    public static readonly WordsHearingSettings Default = new();

    public string Programme { get; init; } = InTheImage;

    public string Model { get; init; } = ModelInTheImage;

    public string Models { get; init; } = ModelsBesideTheImage;

    public int Threads { get; init; } = ThreadsOn(Environment.ProcessorCount);

    public TimeSpan BeforeFirstLook { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan BetweenLooks { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan AfterARecording { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan WhileHearing { get; init; } = TimeSpan.FromSeconds(3);

    public TimeSpan LongestCut { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan LongestHearing { get; init; } = TimeSpan.FromMinutes(20);

    public int AtMostALook { get; init; } = 50;

    public string ModelName => Path.GetFileNameWithoutExtension(Model) is { Length: > 0 } name ? $"{name}+{WhisperInvocation.Way}" : string.Empty;

    public static int ThreadsOn(int processors) => Math.Clamp(processors / 2, 1, MostThreads);
}

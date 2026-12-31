using Carina.Domain.Segments;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Segments;

public static class KnownSpeechModels
{
    private const string WhisperFile = "ggml-large-v3-turbo-q5_0";

    private const string WhisperRevision = "5359861c739e955e79d9a303bcbc70fb988958b1";

    public static SpeechModels On(WordsHearingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new SpeechModels([WhisperLargeV3Turbo(AnotherProgramme.IsOnThisMachine(settings.Programme))]);
    }

    private static SpeechModel WhisperLargeV3Turbo(bool runsHere)
        => new(
            new SpeechModelId("whisperLargeV3Turbo"),
            $"{WhisperFile}+{WhisperInvocation.Way}",
            [
                new SpeechModelFile(
                    $"{WhisperFile}.bin",
                    new Uri($"https://huggingface.co/ggerganov/whisper.cpp/resolve/{WhisperRevision}/{WhisperFile}.bin"),
                    "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2",
                    574_041_195),
            ],
            runsHere);
}

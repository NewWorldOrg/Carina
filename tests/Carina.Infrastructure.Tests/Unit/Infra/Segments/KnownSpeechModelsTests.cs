using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class KnownSpeechModelsTests
{
    [Fact(DisplayName = "BR-CD-032: the words Whisper heard are kept under the very name the recordings already heard hold, so none of them is heard again")]
    public void TheWordsWhisperHeardAreKeptUnderTheVeryNameAlreadyHeld()
        => Assert.Equal("ggml-large-v3-turbo-q5_0+2", Whisper().Name);

    [Fact(DisplayName = "BR-CD-039: Whisper large-v3-turbo is the one model known, fetched as one file from the place whisper.cpp publishes it, at one revision")]
    public void WhisperIsTheOneModelKnown()
    {
        SpeechModel whisper = Whisper();
        SpeechModelFile file = Assert.Single(whisper.Files);

        Assert.Equal("whisperLargeV3Turbo", whisper.Id.Value);
        Assert.Equal("ggml-large-v3-turbo-q5_0.bin", file.Name);
        Assert.Equal(
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-large-v3-turbo-q5_0.bin",
            file.Source.AbsoluteUri);
        Assert.Equal("394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2", file.Sha256);
        Assert.Equal(574_041_195, file.Bytes);
    }

    [Fact(DisplayName = "BR-CD-039: a model is offered where the program that runs it is on this machine, and nowhere else")]
    public void AModelIsOfferedWhereItsProgramIs()
    {
        Assert.Single(KnownSpeechModels.On(new WordsHearingSettings { Programme = "/bin/sh" }).Offered);
        Assert.Empty(KnownSpeechModels.On(new WordsHearingSettings { Programme = "/no/such/whisper-cli" }).Offered);
    }

    private static SpeechModel Whisper() => Assert.Single(KnownSpeechModels.On(new WordsHearingSettings { Programme = "/bin/sh" }).Offered);
}

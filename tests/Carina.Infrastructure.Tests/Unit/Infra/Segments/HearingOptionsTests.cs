using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Configuration;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class HearingOptionsTests
{
    [Fact(DisplayName = "BR-CD-032: nothing configured means the program and the model of the image, and the name kept says how the model was asked")]
    public void NothingConfiguredMeansTheImage()
    {
        WordsHearingSettings settings = Options(("Hearing:Model", " ")).Read();

        Assert.Equal(("/opt/whisper/whisper-cli", "/opt/whisper/ggml-large-v3-turbo-q5_0.bin", "ggml-large-v3-turbo-q5_0+2"), (settings.Programme, settings.Model, settings.ModelName));
    }

    [Fact(DisplayName = "BR-CD-032: the program and the model configured reach the hearing")]
    public void WhatIsConfiguredReachesTheHearing()
    {
        WordsHearingSettings settings = Options(("Hearing:Programme", "/srv/whisper"), ("Hearing:Model", "/srv/a-model.bin")).Read();

        Assert.Equal(("/srv/whisper", "/srv/a-model.bin", "a-model+2"), (settings.Programme, settings.Model, settings.ModelName));
    }

    [Fact(DisplayName = "the speech models are kept beside the image unless another folder is configured")]
    public void TheModelsAreKeptBesideTheImage()
    {
        Assert.Equal("/var/lib/carina/models", Options().Read().Models);
        Assert.Equal("/srv/models", Options(("Hearing:Models", "/srv/models")).Read().Models);
    }

    [Theory(DisplayName = "a program or a model that is not absolute, or a model without a name, stops the process naming the setting")]
    [InlineData("Hearing:Programme", "whisper-cli")]
    [InlineData("Hearing:Model", "a-model.bin")]
    [InlineData("Hearing:Model", "/srv/")]
    [InlineData("Hearing:Models", "models")]
    public void WhatCannotBeReadStopsTheProcess(string key, string value)
    {
        Assert.False(new HearingValidation().Validate(null, Options((key, value))).Succeeded);
        Assert.True(new HearingValidation().Validate(null, Options()).Succeeded);
    }

    [Theory(DisplayName = "BR-CD-032: at most half the processors listen, never more than four and never none")]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(6, 3)]
    [InlineData(8, 4)]
    [InlineData(32, 4)]
    public void AtMostHalfTheProcessorsListen(int processors, int threads) => Assert.Equal(threads, WordsHearingSettings.ThreadsOn(processors));

    private static HearingOptions Options(params (string Key, string Value)[] settings)
    {
        HearingOptions options = new();
        options.ReadFrom(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build());

        return options;
    }
}

using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Segments;

using Microsoft.Extensions.Configuration;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[Trait("Category", "Unit")]
public sealed class HearingOptionsTests
{
    [Fact(DisplayName = "BR-CD-032: nothing configured means the program of the image and the folder of the models beside it")]
    public void NothingConfiguredMeansTheImage()
    {
        WordsHearingSettings settings = Options(("Hearing:Models", " ")).Read();

        Assert.Equal(("/opt/whisper/whisper-cli", "/var/lib/carina/models"), (settings.Programme, settings.Models));
    }

    [Fact(DisplayName = "BR-CD-032: the program and the folder of the models configured reach the hearing")]
    public void WhatIsConfiguredReachesTheHearing()
    {
        WordsHearingSettings settings = Options(("Hearing:Programme", "/srv/whisper"), ("Hearing:Models", "/srv/models")).Read();

        Assert.Equal(("/srv/whisper", "/srv/models"), (settings.Programme, settings.Models));
    }

    [Theory(DisplayName = "a program or a folder of models that is not absolute stops the process naming the setting")]
    [InlineData("Hearing:Programme", "whisper-cli")]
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

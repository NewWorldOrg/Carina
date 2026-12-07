using Carina.Api.Common;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Carina.Api.Tests.Unit.App.Common;

[Trait("Category", "Unit")]
public sealed class UnusableSettingsTests
{
    private const string FirstIsWrong = "The first made-up setting is wrong.";

    private const string SecondIsWrong = "The second made-up setting is wrong.";

    [Fact(DisplayName = "one setting that cannot be used is named by its own message")]
    public void OneUnusableSettingIsNamedByItsMessage()
    {
        OptionsValidationException failure = new("First", typeof(First), [FirstIsWrong]);

        Assert.Equal([FirstIsWrong], UnusableSettings.NamedBy(failure));
    }

    [Fact(DisplayName = "a host that finds two kinds of settings unusable at start names both")]
    public async Task AHostThatFindsTwoKindsOfSettingsUnusableNamesBoth()
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddOptions<First>().Validate(_ => false, FirstIsWrong).ValidateOnStart();
        builder.Services.AddOptions<Second>().Validate(_ => false, SecondIsWrong).ValidateOnStart();
        using IHost host = builder.Build();

        Exception failure = await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync());

        Assert.IsType<AggregateException>(failure);
        Assert.Equal(
            [FirstIsWrong, SecondIsWrong],
            UnusableSettings.NamedBy(failure)!.Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "a start that failed on anything but its settings is not answered as a settings failure")]
    public void AStartThatFailedOnAnythingElseIsLeftAlone()
    {
        Assert.Null(UnusableSettings.NamedBy(new IOException("The made-up port is taken.")));
        Assert.Null(UnusableSettings.NamedBy(new AggregateException(
            new OptionsValidationException("First", typeof(First), [FirstIsWrong]),
            new IOException("The made-up port is taken."))));
        Assert.Null(UnusableSettings.NamedBy(new AggregateException()));
    }

    private sealed class First;

    private sealed class Second;
}

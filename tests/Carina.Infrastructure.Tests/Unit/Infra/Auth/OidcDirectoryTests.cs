using Carina.Domain.Auth;
using Carina.Infrastructure.Auth;
using Carina.Infrastructure.Tests.Fixtures.Thumbnails;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Tests.Unit.Infra.Auth;

[Trait("Category", "Unit")]
public sealed class OidcDirectoryTests
{
    private static readonly DateTime At = new(2026, 8, 19, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AProviderThatAnswersIsFetchedOnceAndHeldForTheRestOfItsWindow()
    {
        await using var harness = new Harness();

        Assert.NotNull((await harness.Directory.ForAsync(Configured(), default)).Value);
        Assert.NotNull((await harness.Directory.ForAsync(Configured(), default)).Value);

        Assert.Single(harness.Idp.Visits);
        Assert.Equal(OidcReach.Reachable, harness.Reachability.State);
    }

    [Fact]
    public async Task OnceTheWindowHasPassedTheDocumentIsReadAgain()
    {
        await using var harness = new Harness();

        Assert.NotNull((await harness.Directory.ForAsync(Configured(), default)).Value);
        harness.Clock.Wind(OidcLoginPolicy.Default.DirectoryLifetime);
        Assert.NotNull((await harness.Directory.ForAsync(Configured(), default)).Value);

        Assert.Equal(2, harness.Idp.Visits.Count);
    }

    [Fact]
    public async Task AProviderOutOfReachIsRecordedAsDegradedRatherThanThrown()
    {
        await using var harness = new Harness();
        harness.Idp.Reachable = false;

        OidcAnswer<OidcEndpoints> asked = await harness.Directory.ForAsync(Configured(), default);

        Assert.Null(asked.Value);
        Assert.Equal("discovery document could not be reached", asked.Fault!.Said);
        Assert.IsType<HttpRequestException>(asked.Fault.Thrown);
        Assert.Equal(OidcReach.OutOfReach, harness.Reachability.State);
    }

    [Fact]
    public async Task AnInstallationWithNoProviderIsNotDegradedBecauseThereIsNothingToReach()
    {
        await using var harness = new Harness();
        harness.Reachability.Record(OidcReach.OutOfReach);

        OidcAnswer<OidcEndpoints> asked = await harness.Directory.ForAsync(OidcSettings.Unconfigured(At), default);

        Assert.Null(asked.Value);
        Assert.Equal(("no identity provider is configured", null), (asked.Fault!.Said, asked.Fault.Thrown));
        Assert.Equal(OidcReach.NotConfigured, harness.Reachability.State);
        Assert.Empty(harness.Idp.Visits);
    }

    [Fact]
    public async Task TheProbeSaysNothingIsConfiguredWhereNothingIs()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings();

        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Equal(OidcReach.NotConfigured, harness.Reachability.State);
    }

    [Fact]
    public async Task TheProbeSurfacesAProviderThatDoesNotAnswerWithoutAnybodyTryingToSignIn()
    {
        await using var harness = new Harness();
        harness.Idp.Reachable = false;
        var settings = new HeldOidcSettings { Settings = Configured() };

        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Equal(OidcReach.OutOfReach, harness.Reachability.State);
    }

    [Fact]
    public async Task AProviderThatStopsAnsweringIsSaidOnceWithWhyHoweverManyRoundsFindItSo()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings { Settings = Configured() };
        harness.Idp.Reachable = false;

        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        HeardLine said = Assert.Single(harness.Heard.Lines);
        Assert.Equal(
            (
                LogLevel.Warning,
                "The identity provider's discovery document could not be read (discovery document could not be reached), "
                + "so signing in through it is degraded until it answers again. The local account still signs in."),
            (said.Level, said.Text));
        Assert.IsType<HttpRequestException>(said.Thrown);
        Assert.Equal("discovery document could not be reached", said.Only("Cause"));
    }

    [Fact]
    public async Task AProviderThatAnswersAgainIsSaidOnce()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings { Settings = Configured() };

        harness.Idp.Reachable = false;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        harness.Idp.Reachable = true;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Equal(
            [
                (LogLevel.Warning, true),
                (LogLevel.Information, false),
            ],
            harness.Heard.Lines.Select(line => (line.Level, line.Thrown is not null)));
        Assert.Equal("The identity provider answers again.", harness.Heard.Lines[1].Text);
    }

    [Fact]
    public async Task AProviderThatStopsAnsweringASecondTimeIsSaidAgain()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings { Settings = Configured() };

        harness.Idp.Reachable = false;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        harness.Idp.Reachable = true;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        harness.Idp.Reachable = false;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Information, LogLevel.Warning],
            harness.Heard.Lines.Select(line => line.Level));
    }

    [Fact]
    public async Task AProviderThatAnswersEveryRoundIsNotSaid()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings { Settings = Configured() };

        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Empty(harness.Heard.Lines);
    }

    [Fact]
    public async Task AProviderTakenOutOfTheSettingsWhileOutOfReachIsNotSaidToAnswerAgain()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings { Settings = Configured() };

        harness.Idp.Reachable = false;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        settings.Settings = null;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        settings.Settings = Configured();
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Equal(
            [LogLevel.Warning, LogLevel.Warning],
            harness.Heard.Lines.Select(line => line.Level));
    }

    [Fact]
    public async Task TheProbeClearsTheDegradedStateOnceTheProviderAnswersAgain()
    {
        await using var harness = new Harness();
        var settings = new HeldOidcSettings { Settings = Configured() };

        harness.Idp.Reachable = false;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);
        harness.Idp.Reachable = true;
        await harness.Probe.ProbeOnceAsync(settings, harness.Directory, default);

        Assert.Equal(OidcReach.Reachable, harness.Reachability.State);
    }

    private static OidcSettings Configured()
        => OidcSettings.Rehydrate(
            OidcSettings.TheOnlyRow,
            MockIdentityProvider.DiscoveryUrl,
            "carina",
            new ClientSecret("the-client-secret"),
            At);

    private sealed class Harness : IAsyncDisposable
    {
        private readonly HttpClient client;

        public Harness()
        {
            client = new HttpClient(Idp);
            Directory = new OidcDirectory(
                new OidcGateway(client),
                new OidcDirectoryCache(),
                Reachability,
                OidcLoginPolicy.Default,
                Clock);
            Probe = new AuthUpkeepJob(
                new ThrowingScopes(),
                Reachability,
                SessionPolicy.Default,
                Clock,
                Heard);
        }

        public HeardOf<AuthUpkeepJob> Heard { get; } = new();

        public MockIdentityProvider Idp { get; } = new();

        public WoundClock Clock { get; } = new(At);

        public OidcReachability Reachability { get; } = new();

        public OidcDirectory Directory { get; }

        public AuthUpkeepJob Probe { get; }

        public ValueTask DisposeAsync()
        {
            Probe.Dispose();
            client.Dispose();
            Idp.Dispose();

            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowingScopes : Microsoft.Extensions.DependencyInjection.IServiceScopeFactory
    {
        public Microsoft.Extensions.DependencyInjection.IServiceScope CreateScope()
            => throw new InvalidOperationException(
                "The probe is driven straight through ProbeOnceAsync here, so it never asks for a scope.");
    }
}

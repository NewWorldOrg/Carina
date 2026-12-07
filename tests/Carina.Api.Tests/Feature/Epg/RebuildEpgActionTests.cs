using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Carina.Api.Services;
using Carina.Api.Tests.Support;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Feature.Epg;

[Trait("Category", "Feature")]
public sealed class RebuildEpgActionTests
{
    [Fact]
    public async Task DiscardingTheWholeGuideNeedsTheWordThatMeansIt()
    {
        await using var feature = new EpgFeature();

        (HttpStatusCode status, _) = await feature.PostAsync("/api/epg/rebuild");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(0, feature.Programmes.Wiped);
    }

    [Fact]
    public async Task AWordThatIsNotTheOneAskedForIsNotEnough()
    {
        await using var feature = new EpgFeature();

        (HttpStatusCode status, _) = await feature.PostAsync(
            "/api/epg/rebuild",
            new { confirm = "yes" });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(0, feature.Programmes.Wiped);
    }

    [Fact]
    public async Task ConfirmedRebuildDiscardsTheGuideAndMovesTheGenerationOn()
    {
        await using var feature = new EpgFeature();

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync(
            "/api/epg/rebuild",
            new { confirm = "discard-everything" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, feature.Programmes.Wiped);
        Assert.Equal(2, body.GetProperty("data").GetProperty("generation").GetInt32());
    }

    [Fact]
    public async Task EachRebuildMovesTheGenerationOnAgain()
    {
        await using var feature = new EpgFeature();

        await feature.PostAsync("/api/epg/rebuild", new { confirm = "discard-everything" });

        (_, JsonElement body) = await feature.PostAsync(
            "/api/epg/rebuild",
            new { confirm = "discard-everything" });

        Assert.Equal(3, body.GetProperty("data").GetProperty("generation").GetInt32());
    }

    [Fact]
    public async Task AFormPostCannotDiscardTheGuide()
    {
        await using var feature = new EpgFeature();
        using var form = new StringContent("confirm=discard-everything", System.Text.Encoding.UTF8);

        form.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

        using HttpResponseMessage response = await feature.Client.PostAsync(
            new Uri("/api/epg/rebuild", UriKind.Relative),
            form);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, feature.Programmes.Wiped);
    }

    [Fact]
    public async Task ARebuildDiscardsTheGuideAndAFreshCollectionRestoresIt()
    {
        await using EpgFeature feature = await CollectedGuide.CollectedOnceAsync();

        HttpStatusCode rebuilt = await CollectedGuide.RebuildAsync(feature);

        Assert.Equal(HttpStatusCode.OK, rebuilt);
        Assert.Equal(1, feature.Programmes.Wiped);
        Assert.Empty(feature.Programmes.Programmes);
    }


    [Fact(DisplayName = "a rebuild is written down once as information with how many programmes were discarded and the generation collection starts over as, and a rebuild that is refused says nothing")]
    public async Task ARebuildIsWrittenDown()
    {
        await using EpgFeature feature = await CollectedGuide.CollectedOnceAsync();
        int held = feature.Programmes.Programmes.Count;

        await feature.PostAsync("/api/epg/rebuild", new { confirm = "yes" });

        Assert.Empty(feature.Heard.By<EpgRebuildService>());

        (HttpStatusCode status, JsonElement body) = await feature.PostAsync("/api/epg/rebuild", new { confirm = "discard-everything" });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.NotEqual(0, held);
        SaidLine said = Assert.Single(feature.Heard.By<EpgRebuildService>());
        Assert.Equal(LogLevel.Information, said.Level);
        Assert.Empty(said.Thrown);
        Assert.Equal(held.ToString(CultureInfo.InvariantCulture), said.Only("Discarded"));
        Assert.Equal(body.GetProperty("data").GetProperty("generation").GetInt32().ToString(CultureInfo.InvariantCulture), said.Only("Generation"));
    }
}

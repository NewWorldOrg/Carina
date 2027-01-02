using System.Globalization;

using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Events;
using Carina.Api.Extensions;
using Carina.Api.Live;
using Carina.Api.Logos;
using Carina.Api.OpenApi;
using Carina.Api.Playback;
using Carina.Api.Responder;
using Carina.Api.Responder.Playback;
using Carina.Api.Services;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Streaming;
using Carina.Domain.Thumbnails;
using Carina.Domain.Viewing;
using Carina.Infrastructure.DependencyInjection;
using Carina.Infrastructure.Events;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Logging.AddConsoleLinesWithTheirTime().KeepLinesInTheDatabase().KeepRequestLinesOut();

builder.Services
    .AddControllers(options => options.Filters.Add(new ProducesAttribute("application/json")))
    .AddJsonOptions(options => WireJson.Configure(options.JsonSerializerOptions))
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = UnreadableInputRefusal.Answer);
builder.Services.ConfigureHttpJsonOptions(options => WireJson.Configure(options.SerializerOptions));
builder.Services.AddApplicationServices();
builder.Services.AddFrameSurfaces();
builder.Services.AddTrustedProxies(builder.Configuration);
builder.Services.AddPublicOrigin(builder.Configuration);
builder.Services.AddCarinaInfrastructure(builder.Configuration);
builder.Services
    .AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
        SessionAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddOpenApi(options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
    options.AddDocumentTransformer<ApiDocumentTransformer>();
    options.AddSchemaTransformer<StringEnumSchemaTransformer>();
    options.AddSchemaTransformer<WireChoicesSchemaTransformer>();
    options.AddSchemaTransformer<RuleKindsSchemaTransformer>();
    options.AddSchemaTransformer<MoveIdsSchemaTransformer>();
    options.AddOperationTransformer<DefaultDenyResponseTransformer>();
    options.AddOperationTransformer<UnhandledFailureResponseTransformer>();
    options.AddOperationTransformer<OperationNamingTransformer>();
    options.AddOperationTransformer<SearchVocabularyTransformer>();
    options.AddOperationTransformer<QueryInputTransformer>();
    options.AddOperationTransformer<QueryEnumSchemaTransformer>();
});

WebApplication app = builder.Build();


app.UseWebSockets();
app.UseMiddleware<UnhandledFailureMiddleware>();
app.UseForwardedHeaders();
app.UseMiddleware<ForwardedHeadersDiagnosticMiddleware>();
app.UseCors();
app.UseCookiePolicy(SessionCookiePolicy.Options);
app.UseAuthentication();
app.UseMiddleware<DefaultDenyAuthenticationMiddleware>();
app.UseMiddleware<StateChangingRequestMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().WithEffect(EndpointEffect.Reading);
}

app.MapControllers();
app.MapGet(AppEventStream.Path, (HttpContext context, AppEventHub hub, EventStreamRecord record) =>
    AppEventStream.Invoke(context, hub, record)).ExcludeFromDescription().WithEffect(EndpointEffect.Reading);

app.MapGet(
        ProgrammeFeedStream.Path,
        (HttpContext context, ProgrammeFeedService feed, ProgrammeFeedReaders readers, EventStreamRecord record) =>
            ProgrammeFeedStream.Invoke(context, feed, readers, record))
    .ExcludeFromDescription()
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        LiveWire.Path,
        (HttpContext context,
            ILiveSessionManager sessions,
            ISoundOnAir onAir,
            ILiveDepartureLedger departures,
            LiveWireSettings settings,
            IHostApplicationLifetime running,
            TimeProvider clock,
            ILiveEncoderSelector encoders,
            LiveWires wires) =>
            LiveWire.Invoke(context, sessions, onAir, departures, settings, running, clock, encoders, wires))
    .ExcludeFromDescription()
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        LiveStreamDelivery.Path,
        (HttpContext context, int networkId, int serviceId, ILiveSessionManager sessions) =>
            LiveStreamDelivery.Invoke(context, networkId, serviceId, sessions))
    .ExcludeFromDescription()
    .WithEffect(EndpointEffect.Reading)
    .Ticketed();

app.MapGet(
        LiveStreamDelivery.WithTheTicketInThePath,
        (HttpContext context,
                int networkId,
                int serviceId,
                string? name,
                ILiveSessionManager sessions,
                ISoundOnAir onAir,
                ILiveEncoderSelector encoders,
                IHlsKeys keys) =>
            LiveStreamDelivery.InvokeWithTheTicketInThePath(context, networkId, serviceId, name, sessions, onAir, encoders, keys))
    .ExcludeFromDescription()
    .WithEffect(EndpointEffect.Reading)
    .Ticketed();

app.MapGet(
        LiveHlsDelivery.Path,
        (HttpContext context,
                int networkId,
                int serviceId,
                ILiveSessionManager sessions,
                ISoundOnAir onAir,
                ILiveEncoderSelector encoders,
                IHlsKeys keys) =>
            LiveHlsDelivery.Invoke(context, networkId, serviceId, sessions, onAir, encoders, keys))
    .WithName(LiveHlsDelivery.ThePlaylistIsCalled)
    .WithTags(LiveSurfaces.Tag)
    .WithSummary(LiveSurfaces.HowALiveChannelIsWatchedThroughAPlaylist)
    .Produces(StatusCodes.Status200OK, contentType: LiveHlsPlaylists.MediaType)
    .Reads(LiveSurfaces.WhichProfileThePlaylistIsEncodedIn, LiveSurfaces.WhichSoundThePlaylistCarries)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(LiveHlsDelivery.ThePlaylistOfAKey, (HttpContext context, string key, IHlsKeys keys) =>
    LiveHlsDelivery.ThePlaylist(context, key, keys)).ExcludeFromDescription().WithEffect(EndpointEffect.Reading).OpenedByItsKey();

app.MapGet(LiveHlsDelivery.TheInitialisationOfAKey, (HttpContext context, string key, IHlsKeys keys) =>
    LiveHlsDelivery.TheInitialisation(context, key, keys)).ExcludeFromDescription().WithEffect(EndpointEffect.Reading).OpenedByItsKey();

app.MapGet(LiveHlsDelivery.ASegmentOfAKey, (HttpContext context, string key, long number, IHlsKeys keys) =>
    LiveHlsDelivery.ASegment(context, key, number, keys)).ExcludeFromDescription().WithEffect(EndpointEffect.Reading).OpenedByItsKey();

app.MapMethods(
        HybridcastAppDelivery.Path,
        FrameSurfaces.Methods,
        (HttpContext context, int networkId, int serviceId, string? uri, DataBroadcastRelayService relay) =>
            HybridcastAppDelivery.Invoke(context, networkId, serviceId, uri, relay))
    .ExcludeFromDescription()
    .WithEffect(EndpointEffect.Reading)
    .Ticketed()
    .OpenToTheFrame();

app.MapGet(
        HybridcastSocketDelivery.Path,
        (HttpContext context, int networkId, int serviceId, string? uri, DataBroadcastRelayService relay) =>
            HybridcastSocketDelivery.Invoke(context, networkId, serviceId, uri, relay))
    .ExcludeFromDescription()
    .WithEffect(EndpointEffect.Reading)
    .Ticketed()
    .OpenToTheFrame();

app.MapMethods(VideoDelivery.Path, VideoDelivery.Methods, (HttpContext context, string id, PlaybackService playback) =>
    VideoDelivery.Invoke(context, id, playback)).ExcludeFromDescription().WithEffect(EndpointEffect.Reading).Ticketed();

app.MapMethods(VideoDelivery.WithTheTicketInThePath, VideoDelivery.Methods, (HttpContext context, string id, PlaybackService playback) =>
    VideoDelivery.Invoke(context, id, playback)).ExcludeFromDescription().WithEffect(EndpointEffect.Reading).Ticketed();

app.MapGet(
        PlayDelivery.Path,
        (HttpContext context,
                string id,
                PlaybackService playback,
                IOnTheFlyPlayer player,
                PlaybackChapterService chapters,
                IPlaybackPositionRepository positions,
                CaptionService captions,
                ILiveEncoderSelector encoders) =>
            PlayDelivery.Invoke(context, id, playback, player, chapters, positions, captions, encoders))
    .WithName(PlaybackSurfaces.PlayingIsCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.HowARecordingIsPlayedInABrowser)
    .Produces<BaseResponder<PlaybackPlanResponder>>(StatusCodes.Status200OK, PlayDelivery.Json)
    .Reads(
        PlaybackSurfaces.WhereThePlayingStarts,
        PlaybackSurfaces.WhichProfileThePictureIsEncodedIn,
        PlaybackSurfaces.WhichFormatThePictureIsEncodedIn,
        PlaybackSurfaces.WhichSoundIsCarried,
        PlaybackSurfaces.WhichOfTheTwoFilesIsPlayed,
        PlaybackSurfaces.WhatThisBrowserDecodes)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        RecordingHlsDelivery.Path,
        (HttpContext context,
                string id,
                PlaybackService playback,
                IOnTheFlyPlayer player,
                IPlaybackPositionRepository positions,
                IHlsKeys keys) =>
            RecordingHlsDelivery.Invoke(context, id, playback, player, positions, keys))
    .WithName(RecordingHlsDelivery.ThePlaylistIsCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.HowARecordingIsWatchedThroughAPlaylist)
    .Produces(StatusCodes.Status200OK, contentType: LiveHlsPlaylists.MediaType)
    .Reads(
        PlaybackSurfaces.WhereThePlayingStarts,
        PlaybackSurfaces.WhichProfileThePictureIsEncodedIn,
        PlaybackSurfaces.WhichSoundIsCarried)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        CaptionDelivery.Path,
        (HttpContext context, string id, PlaybackService playback, CaptionService captions) =>
            CaptionDelivery.Invoke(context, id, playback, captions))
    .WithName(PlaybackSurfaces.TheCaptionsAreCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.TheCaptionsOfARecording)
    .Produces<BaseResponder<CaptionWindowResponder>>(StatusCodes.Status200OK, PlayDelivery.Json)
    .Produces<BaseResponder<CaptionWindowResponder>>(StatusCodes.Status400BadRequest, PlayDelivery.Json)
    .Produces<BaseResponder<CaptionWindowResponder>>(StatusCodes.Status404NotFound, PlayDelivery.Json)
    .Produces<BaseResponder<CaptionWindowResponder>>(StatusCodes.Status409Conflict, PlayDelivery.Json)
    .Reads(
        PlaybackSurfaces.WhereTheCaptionsStart,
        PlaybackSurfaces.WhichFileTheCaptionsArePlacedOn,
        PlaybackSurfaces.WhatThisBrowserDecodesForItsCaptions)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        DataBroadcastDelivery.Path,
        (HttpContext context, string id, PlaybackService playback, DataBroadcastService broadcast) =>
            DataBroadcastDelivery.Invoke(context, id, playback, broadcast))
    .WithName(PlaybackSurfaces.TheDataBroadcastIsCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.TheDataBroadcastOfARecording)
    .Produces<BaseResponder<DataBroadcastTimelineResponder>>(StatusCodes.Status200OK, PlayDelivery.Json)
    .Produces<BaseResponder<DataBroadcastTimelineResponder>>(StatusCodes.Status400BadRequest, PlayDelivery.Json)
    .Produces<BaseResponder<DataBroadcastTimelineResponder>>(StatusCodes.Status404NotFound, PlayDelivery.Json)
    .Produces<BaseResponder<DataBroadcastTimelineResponder>>(StatusCodes.Status409Conflict, PlayDelivery.Json)
    .Reads(
        PlaybackSurfaces.WhereTheDataBroadcastStarts,
        PlaybackSurfaces.WhichFileTheDataBroadcastIsPlacedOn,
        PlaybackSurfaces.WhatThisBrowserDecodesForItsDataBroadcast)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        DataBroadcastDelivery.ModulePath,
        (HttpContext context,
                string id,
                string tag,
                string download,
                string module,
                string version,
                DataBroadcastService broadcast) =>
            DataBroadcastDelivery.InvokeModule(context, id, tag, download, module, version, broadcast))
    .WithName(PlaybackSurfaces.AModuleOfTheDataBroadcastIsCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.AModuleOfTheDataBroadcast)
    .Produces(StatusCodes.Status200OK, contentType: DataBroadcastDelivery.MediaType)
    .Produces(StatusCodes.Status304NotModified)
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status404NotFound)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        ThumbnailDelivery.Path,
        (HttpContext context, string id, IDrawnThumbnails drawn) =>
            ThumbnailDelivery.Invoke(context, id, drawn))
    .WithName(PlaybackSurfaces.ThePictureIsCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.ThePictureDrawnOfARecording)
    .Produces(StatusCodes.Status200OK, contentType: ThumbnailDelivery.MediaType)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        ScrubDelivery.Path,
        (HttpContext context, string id, IScrubFrames frames) =>
            ScrubDelivery.Invoke(context, id, frames))
    .WithName(PlaybackSurfaces.TheFrameIsCalled)
    .WithTags(PlaybackSurfaces.Tag)
    .WithSummary(PlaybackSurfaces.AFrameFromWhereTheSliderIs)
    .Produces(StatusCodes.Status200OK, contentType: ScrubDelivery.MediaType)
    .Reads(PlaybackSurfaces.WhereTheFrameIsTakenFrom)
    .WithEffect(EndpointEffect.Reading);

app.MapGet(
        LogoDelivery.Path,
        (HttpContext context, int networkId, int serviceId, IStationLogoRepository logos) =>
            LogoDelivery.Invoke(context, networkId, serviceId, logos))
    .WithName(LogoSurfaces.TheLogoIsCalled)
    .WithTags(LogoSurfaces.Tag)
    .WithSummary(LogoSurfaces.TheLogoOfAStation)
    .Produces(StatusCodes.Status200OK, contentType: LogoDelivery.MediaType)
    .Produces(StatusCodes.Status304NotModified)
    .Produces(StatusCodes.Status404NotFound)
    .WithEffect(EndpointEffect.Reading);

try
{
    app.Run();
}
catch (Exception failure) when (UnusableSettings.NamedBy(failure) is { } named)
{
    foreach (string setting in named)
    {
        Console.Error.WriteLine(setting);
    }

    Console.Error.WriteLine(UnusableSettings.NothingWasServed);

    return UnusableSettings.ExitCode;
}

return 0;

public partial class Program;
